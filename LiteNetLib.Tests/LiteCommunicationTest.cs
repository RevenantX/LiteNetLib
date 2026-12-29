using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using LiteNetLib.Layers;
using LiteNetLib.Tests.TestUtility;
using LiteNetLib.Utils;

using NUnit.Framework;

namespace LiteNetLib.Tests
{
    [TestFixture]
    [Category("Communication")]
    public class LiteCommunicationTest
    {
        const int TestTimeout = 4000;
        [SetUp]
        public void Init()
        {
            NetDebug.Logger = new LibErrorChecker();
            ManagerStack = new LiteNetManagerStack(DefaultAppKey, DefaultPort);
        }

        [TearDown]
        public void TearDown()
        {
            ManagerStack?.Dispose();
        }

        private static readonly int DefaultPort = TestPorts.ForFramework(9050);
        private static readonly int ReconnectPort = TestPorts.ForFramework(10123);
        private static readonly int ReuseClientPort = TestPorts.ForFramework(9049);
        private const string DefaultAppKey = "test_server";
        private static readonly byte[] DefaultAppKeyBytes = [12, 0, 116, 101, 115, 116, 95, 115, 101, 114, 118, 101, 114];

        public LiteNetManagerStack ManagerStack { get; set; }

        private sealed class AcceptRegistrationLayer : PacketLayerBase
        {
            private const byte ConnectAcceptProperty = 7;
            private readonly bool _dropFirstAccept;
            private int _acceptCount;
            private int _unregisteredAcceptCount;

            public LiteNetManager Manager { get; set; }
            public int AcceptCount => Volatile.Read(ref _acceptCount);
            public int UnregisteredAcceptCount => Volatile.Read(ref _unregisteredAcceptCount);

            public AcceptRegistrationLayer(bool dropFirstAccept) : base(0) =>
                _dropFirstAccept = dropFirstAccept;

            public override void ProcessInboundPacket(ref IPEndPoint endPoint, ref byte[] data, ref int length) { }

            public override void ProcessOutBoundPacket(ref IPEndPoint endPoint, ref byte[] data, ref int offset, ref int length)
            {
                if (length == 0 || (data[offset] & 0x1F) != ConnectAcceptProperty)
                    return;

                if (endPoint is not LiteNetPeer peer || Manager.GetPeerById(peer.Id) != peer)
                    Interlocked.Increment(ref _unregisteredAcceptCount);
                if (Interlocked.Increment(ref _acceptCount) == 1 && _dropFirstAccept)
                    length = 0;
            }
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        [CancelAfter(TestTimeout)]
        public void ConnectAcceptIsSentAfterPeerRegistration(bool useNetManager, bool dropFirstAccept)
        {
            var layer = new AcceptRegistrationLayer(dropFirstAccept);
            LiteNetManager server;
            if (useNetManager)
            {
                var listener = new EventBasedNetListener();
                listener.ConnectionRequestEvent += request => request.Accept();
                server = new NetManager(listener, layer);
            }
            else
            {
                var listener = new EventBasedLiteNetListener();
                listener.ConnectionRequestEvent += request => request.Accept();
                server = new LiteNetManager(listener, layer);
            }
            layer.Manager = server;
            var client = new LiteNetManager(new EventBasedLiteNetListener()) { ReconnectDelay = 25 };
            try
            {
                Assert.That(server.Start(0), Is.True);
                Assert.That(client.Start(), Is.True);
                client.Connect("127.0.0.1", server.LocalPort, DefaultAppKey);

                for (int i = 0; i < 200 && (server.ConnectedPeersCount != 1 || client.ConnectedPeersCount != 1); i++)
                {
                    server.PollEvents();
                    Thread.Sleep(15);
                }

                Assert.That(server.ConnectedPeersCount, Is.EqualTo(1));
                Assert.That(client.ConnectedPeersCount, Is.EqualTo(1));
                Assert.That(layer.AcceptCount, Is.GreaterThanOrEqualTo(dropFirstAccept ? 2 : 1));
                Assert.That(layer.UnregisteredAcceptCount, Is.Zero);
            }
            finally
            {
                client.Stop();
                server.Stop();
            }
        }

        [Test, CancelAfter(TestTimeout)]
        public void SendImmediatelyAfterConnect()
        {
            var server = ManagerStack.Server(1);
            var client = ManagerStack.Client(1);
            byte[] expected = [1, 2, 3];
            byte[] received = null;
            DisconnectInfo? disconnectInfo = null;

            ManagerStack.ServerListener(1).NetworkReceiveEvent += (_, reader, _) =>
                received = reader.GetRemainingBytes();
            ManagerStack.ClientListener(1).PeerConnectedEvent += peer =>
            {
                peer.Send(expected, DeliveryMethod.ReliableOrdered);
                client.TriggerUpdate();
            };
            ManagerStack.ClientListener(1).PeerDisconnectedEvent += (_, info) => disconnectInfo = info;

            client.Connect("127.0.0.1", DefaultPort, DefaultAppKey);
            for (int i = 0; i < 200 && received == null && !disconnectInfo.HasValue; i++)
            {
                server.PollEvents();
                client.PollEvents();
                Thread.Sleep(15);
            }

            Assert.That(disconnectInfo, Is.Null);
            Assert.That(received, Is.EqualTo(expected));
            Assert.That(server.ConnectedPeersCount, Is.EqualTo(1));
            Assert.That(client.ConnectedPeersCount, Is.EqualTo(1));
        }

        [Test, CancelAfter(10000)]
        public void FirstMessagesSentFromSeveralThreadsAreDelivered()
        {
            const int clientCount = 200;
            const int threadCount = 4;
            int receivedCount = 0;
            var listener = new EventBasedLiteNetListener();
            listener.ConnectionRequestEvent += request => request.Accept();
            listener.NetworkReceiveEvent += (_, _, _) => receivedCount++;
            var server = new LiteNetManager(listener);
            var clients = new LiteNetManager[clientCount];
            var peers = new LiteNetPeer[clientCount];

            void UpdateUntil(Func<bool> condition)
            {
                for (int i = 0; i < 100 && !condition(); i++)
                {
                    foreach (var client in clients)
                    {
                        client.PollEvents();
                        client.ManualUpdate(15);
                    }
                    server.PollEvents();
                    server.ManualUpdate(15);
                    Thread.Sleep(5);
                }
            }

            try
            {
                Assert.That(server.StartInManualMode(0), Is.True);
                for (int i = 0; i < clientCount; i++)
                {
                    clients[i] = new LiteNetManager(new EventBasedLiteNetListener());
                    Assert.That(clients[i].StartInManualMode(0), Is.True);
                    peers[i] = clients[i].Connect("127.0.0.1", server.LocalPort, DefaultAppKey);
                }
                UpdateUntil(() => Array.TrueForAll(peers, peer => peer.ConnectionState == ConnectionState.Connected));

                Assert.That(server.ConnectedPeersCount, Is.EqualTo(clientCount));

                //all threads send first message of every peer at once
                var readyThreads = new int[clientCount];
                var threads = new Thread[threadCount];
                for (int i = 0; i < threadCount; i++)
                {
                    threads[i] = new Thread(() =>
                    {
                        for (int p = 0; p < clientCount; p++)
                        {
                            Interlocked.Increment(ref readyThreads[p]);
                            while (Volatile.Read(ref readyThreads[p]) != threadCount)
                                Thread.Yield();
                            peers[p].Send(new byte[] { 1 }, DeliveryMethod.ReliableOrdered);
                        }
                    });
                    threads[i].Start();
                }
                foreach (var thread in threads)
                    thread.Join();
                UpdateUntil(() => receivedCount == clientCount * threadCount);

                Assert.That(receivedCount, Is.EqualTo(clientCount * threadCount));
            }
            finally
            {
                foreach (var client in clients)
                    client?.Stop();
                server.Stop();
            }
        }

        private sealed class LogicThreadSendLayer : PacketLayerBase
        {
            public Action OnSend;

            public LogicThreadSendLayer() : base(0) { }

            public override void ProcessInboundPacket(ref IPEndPoint endPoint, ref byte[] data, ref int length) { }

            public override void ProcessOutBoundPacket(ref IPEndPoint endPoint, ref byte[] data, ref int offset, ref int length)
            {
                if (Thread.CurrentThread.Name == "LogicThread")
                    OnSend?.Invoke();
            }
        }

        [Test, CancelAfter(TestTimeout)]
        public void ReconnectWhileOldPeerIsRemoved()
        {
            var listener = new EventBasedLiteNetListener();
            listener.ConnectionRequestEvent += request => request.Accept();
            var server = new LiteNetManager(listener);
            var otherServer = new LiteNetManager(listener);
            var layer = new LogicThreadSendLayer();
            var client = new LiteNetManager(new EventBasedLiteNetListener(), layer) { PingInterval = 1, DisconnectTimeout = 500 };
            try
            {
                Assert.That(server.Start(0), Is.True);
                Assert.That(otherServer.Start(0), Is.True);
                Assert.That(client.Start(), Is.True);

                void PollUntil(Func<bool> condition)
                {
                    for (int i = 0; i < 100 && !condition(); i++)
                    {
                        server.PollEvents();
                        otherServer.PollEvents();
                        client.PollEvents();
                        Thread.Sleep(15);
                    }
                }

                //peers are updated from last to first, so ping to other server is sent after the check of the old peer
                client.Connect("127.0.0.1", otherServer.LocalPort, DefaultAppKey);
                var oldPeer = client.Connect("127.0.0.1", server.LocalPort, DefaultAppKey);
                PollUntil(() => client.ConnectedPeersCount == 2);
                client.DisconnectPeerForce(oldPeer);

                LiteNetPeer newPeer = null;
                int sendsAfterTimeout = 0;
                layer.OnSend = () =>
                {
                    //first send is in the update where the timeout passed, second in the one that removes the old peer
                    if (oldPeer.TimeSinceLastPacket > client.DisconnectTimeout && ++sendsAfterTimeout == 2)
                        newPeer = client.Connect("127.0.0.1", server.LocalPort, DefaultAppKey);
                };
                PollUntil(() => newPeer != null && newPeer.ConnectionState == ConnectionState.Connected);

                Assert.That(newPeer, Is.Not.Null);
                Assert.That(client.GetPeerById(newPeer.Id), Is.SameAs(newPeer));
                Assert.That(newPeer.ConnectionState, Is.EqualTo(ConnectionState.Connected));
            }
            finally
            {
                client.Stop();
                otherServer.Stop();
                server.Stop();
            }
        }

        [Test, CancelAfter(TestTimeout)]
        public void ConnectionByIpV4()
        {
            var server = ManagerStack.Server(1);
            var client = ManagerStack.Client(1);
            client.Connect("127.0.0.1", DefaultPort, DefaultAppKey);

            while (server.ConnectedPeersCount != 1 || client.ConnectedPeersCount != 1)
            {
                Thread.Sleep(15);
                server.PollEvents();
            }

            Assert.That(server.ConnectedPeersCount, Is.EqualTo(1));
            Assert.That(client.ConnectedPeersCount, Is.EqualTo(1));
        }

        [Test, CancelAfter(TestTimeout)]
        public void P2PConnect()
        {
            var client1 = ManagerStack.Client(1);
            var client2 = ManagerStack.Client(2);

            client1.Connect("127.0.0.1", client2.LocalPort, DefaultAppKey);
            client2.Connect("127.0.0.1", client1.LocalPort, DefaultAppKey);

            while (client1.ConnectedPeersCount != 1 || client2.ConnectedPeersCount != 1)
            {
                Thread.Sleep(15);
                client1.PollEvents();
                client2.PollEvents();
            }

            Assert.That(client1.ConnectedPeersCount, Is.EqualTo(1));
            Assert.That(client2.ConnectedPeersCount, Is.EqualTo(1));
        }

        [Test, CancelAfter(TestTimeout)]
        public void EmptyReliableMessageDoesNotLoseOthers()
        {
            var server = ManagerStack.Server(1);
            var client = ManagerStack.Client(1);
            var receivedSizes = new List<int>();
            ManagerStack.ServerListener(1).NetworkReceiveEvent += (_, reader, _) => receivedSizes.Add(reader.AvailableBytes);
            ManagerStack.ClientListener(1).PeerConnectedEvent += peer =>
            {
                peer.Send(new byte[1], DeliveryMethod.ReliableOrdered);
                peer.Send(new byte[0], DeliveryMethod.ReliableOrdered);
                peer.Send(new byte[2], DeliveryMethod.ReliableOrdered);
            };
            client.Connect("127.0.0.1", DefaultPort, DefaultAppKey);

            for (int i = 0; i < 60 && receivedSizes.Count < 3; i++)
            {
                Thread.Sleep(15);
                server.PollEvents();
                client.PollEvents();
            }

            Assert.That(receivedSizes, Is.EqualTo(new[] { 1, 0, 2 }));
        }

        [Test, CancelAfter(TestTimeout)]
        public void SequencedIsReceivedAsSequenced()
        {
            var server = ManagerStack.Server(1);
            var client = ManagerStack.Client(1);
            DeliveryMethod? receivedMethod = null;
            ManagerStack.ServerListener(1).NetworkReceiveEvent += (_, _, method) => receivedMethod = method;
            ManagerStack.ClientListener(1).PeerConnectedEvent += peer => peer.Send(new byte[1], DeliveryMethod.Sequenced);
            client.Connect("127.0.0.1", DefaultPort, DefaultAppKey);

            var cancellationToken = TestContext.CurrentContext.CancellationToken;
            while (receivedMethod == null)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Thread.Sleep(15);
                server.PollEvents();
                client.PollEvents();
            }

            Assert.That(receivedMethod, Is.EqualTo(DeliveryMethod.Sequenced));
        }

        [Test, CancelAfter(TestTimeout)]
        public void ConnectAfterRestartWithPendingRequest()
        {
            var server = ManagerStack.Server(1);
            var client = ManagerStack.Client(1);
            client.Connect("127.0.0.1", DefaultPort, DefaultAppKey);

            //request is received, but server is restarted before PollEvents
            Thread.Sleep(200);
            server.Stop();
            Assert.That(server.Start(DefaultPort), Is.True);

            for (int i = 0; i < 100 && client.ConnectedPeersCount != 1; i++)
            {
                Thread.Sleep(15);
                server.PollEvents();
            }

            Assert.That(client.ConnectedPeersCount, Is.EqualTo(1));
        }

        [Test]
        public void FailedRecoveryBindKeepsManagerRunningAndAllowsRetry()
        {
            var manager = new LiteNetManager(new EventBasedLiteNetListener());
            using var occupiedSocket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            occupiedSocket.Bind(new IPEndPoint(IPAddress.Any, 0));
            Assert.That(manager.StartInManualMode(0), Is.True);

            var logger = NetDebug.Logger;
            NetDebug.Logger = null;
            try
            {
                typeof(LiteNetManager)
                    .GetField("NotConnected", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    .SetValue(manager, true);

                var occupiedPort = ((IPEndPoint)occupiedSocket.LocalEndPoint).Port;
                Assert.That(manager.Start(IPAddress.Any, IPAddress.IPv6Any, occupiedPort, true), Is.False);
                Assert.That(manager.IsRunning, Is.True);
                Assert.That(manager.StartInManualMode(0), Is.True);
            }
            finally
            {
                manager.Stop();
                NetDebug.Logger = logger;
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        [CancelAfter(TestTimeout)]
        public void TooBigDisconnectDataIsDropped(bool rejectForce)
        {
            var serverListener = new EventBasedLiteNetListener();
            var clientListener = new EventBasedLiteNetListener();
            var server = new LiteNetManager(serverListener);
            var client = new LiteNetManager(clientListener);
            int receivedBytes = -1;
            var tooBigData = new byte[NetConstants.InitialMtu];
            serverListener.ConnectionRequestEvent += request =>
            {
                if (rejectForce)
                    request.RejectForce(tooBigData);
                else
                    request.Accept();
            };
            serverListener.PeerConnectedEvent += peer => peer.Disconnect(tooBigData);
            clientListener.PeerDisconnectedEvent += (_, info) => receivedBytes = info.AdditionalData.AvailableBytes;
            var logger = NetDebug.Logger;
            NetDebug.Logger = null; //error about too big data is expected
            try
            {
                Assert.That(server.Start(0), Is.True);
                Assert.That(client.Start(), Is.True);
                client.Connect("127.0.0.1", server.LocalPort, DefaultAppKey);
                var cancellationToken = TestContext.CurrentContext.CancellationToken;
                while (receivedBytes == -1)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    Thread.Sleep(15);
                    server.PollEvents();
                    client.PollEvents();
                }

                Assert.That(receivedBytes, Is.Zero);
            }
            finally
            {
                client.Stop();
                server.Stop();
                NetDebug.Logger = logger;
            }
        }

        [Test, CancelAfter(TestTimeout)]
        public void P2PConnectWithSpan()
        {
            var client1 = ManagerStack.Client(1);
            var client2 = ManagerStack.Client(2);

            IPEndPoint endPoint1 = new IPEndPoint(IPAddress.Loopback, client2.LocalPort);
            IPEndPoint endPoint2 = new IPEndPoint(IPAddress.Loopback, client1.LocalPort);
            client1.Connect(endPoint1, DefaultAppKeyBytes.AsSpan());
            client2.Connect(endPoint2, DefaultAppKeyBytes.AsSpan());

            while (client1.ConnectedPeersCount != 1 || client2.ConnectedPeersCount != 1)
            {
                Thread.Sleep(15);
                client1.PollEvents();
                client2.PollEvents();
            }

            Assert.That(client1.ConnectedPeersCount, Is.EqualTo(1));
            Assert.That(client2.ConnectedPeersCount, Is.EqualTo(1));
        }

        [Test, CancelAfter(TestTimeout)]
        public void ConnectionByIpV4Unsynced()
        {
            var server = ManagerStack.Server(1);
            server.UnsyncedEvents = true;
            var client = ManagerStack.Client(1);
            client.UnsyncedEvents = true;
            client.Connect("127.0.0.1", DefaultPort, DefaultAppKey);

            while (server.ConnectedPeersCount != 1 || client.ConnectedPeersCount != 1)
            {
                Thread.Sleep(15);
            }

            Assert.That(server.ConnectedPeersCount, Is.EqualTo(1));
            Assert.That(client.ConnectedPeersCount, Is.EqualTo(1));
        }

        [Test, CancelAfter(TestTimeout)]
        public void DeliveryTest()
        {
            var server = ManagerStack.Server(1);
            var client = ManagerStack.Client(1);
            bool msgDelivered = false;
            bool msgReceived = false;
            const int testSize = 250 * 1024;
            ManagerStack.ClientListener(1).DeliveryEvent += (peer, obj) =>
            {
                Assert.That((int)obj, Is.EqualTo(5));
                msgDelivered = true;
            };
            ManagerStack.ClientListener(1).PeerConnectedEvent += peer =>
            {
                int testData = 5;
                byte[] arr = new byte[testSize];
                arr[0] = 196;
                arr[7000] = 32;
                arr[12499] = 200;
                arr[testSize - 1] = 254;
                peer.SendWithDeliveryEvent(arr, DeliveryMethod.ReliableUnordered, testData);
            };
            ManagerStack.ServerListener(1).NetworkReceiveEvent += (peer, reader, method) =>
            {
                Assert.That(reader.UserDataSize, Is.EqualTo(testSize));
                Assert.That(reader.RawData[reader.UserDataOffset], Is.EqualTo(196));
                Assert.That(reader.RawData[reader.UserDataOffset + 7000], Is.EqualTo(32));
                Assert.That(reader.RawData[reader.UserDataOffset + 12499], Is.EqualTo(200));
                Assert.That(reader.RawData[reader.UserDataOffset + testSize - 1], Is.EqualTo(254));
                msgReceived = true;
            };

            client.Connect("127.0.0.1", DefaultPort, DefaultAppKey);

            while (server.ConnectedPeersCount != 1 || client.ConnectedPeersCount != 1 || !msgDelivered || !msgReceived)
            {
                Thread.Sleep(15);
                server.PollEvents();
                client.PollEvents();
            }

            Assert.That(server.ConnectedPeersCount, Is.EqualTo(1));
            Assert.That(client.ConnectedPeersCount, Is.EqualTo(1));
        }

        [Test, CancelAfter(TestTimeout)]
        public void PeerNotFoundTest()
        {
            var server = ManagerStack.Server(1);
            var client = ManagerStack.Client(1);
            DisconnectInfo? disconnectInfo = null;
            ManagerStack.ClientListener(1).PeerDisconnectedEvent += (peer, info) => disconnectInfo = info;
            client.Connect("127.0.0.1", DefaultPort, DefaultAppKey);

            while (server.ConnectedPeersCount != 1 || client.ConnectedPeersCount != 1)
            {
                Thread.Sleep(15);
                server.PollEvents();
            }
            server.Stop(false);
            server.Start(DefaultPort);
            while (client.ConnectedPeersCount == 1)
            {
                Thread.Sleep(15);
            }
            client.PollEvents();

            Assert.That(server.ConnectedPeersCount, Is.EqualTo(0));
            Assert.That(client.ConnectedPeersCount, Is.EqualTo(0));
            Assert.That(disconnectInfo.HasValue, Is.True);
            Assert.That(disconnectInfo.Value.Reason, Is.EqualTo(DisconnectReason.PeerNotFound));
        }

        [Test, CancelAfter(10000)]
        public void ConnectionFailedTest()
        {
            var client = ManagerStack.Client(1);

            var result = false;
            DisconnectInfo disconnectInfo = default;

            ManagerStack.ClientListener(1).PeerDisconnectedEvent += (peer, info) =>
            {
                result = true;
                disconnectInfo = info;
            };

            client.Connect("127.0.0.2", DefaultPort, DefaultAppKey);

            while (!result)
            {
                Thread.Sleep(15);
                client.PollEvents();
            }

            Assert.That(result, Is.True);
            Assert.That(disconnectInfo.Reason, Is.EqualTo(DisconnectReason.ConnectionFailed));
        }

        [Test, CancelAfter(10000)]
        public void NetPeerDisconnectTimeout()
        {
            var client = ManagerStack.Client(1);
            var server = ManagerStack.Server(1);

            //Default 5 sec timeout for local network is too mach, set 1 for test
            server.DisconnectTimeout = 1000;

            var clientServerPeer = client.Connect("127.0.0.1", DefaultPort, DefaultAppKey);

            while (clientServerPeer.ConnectionState != ConnectionState.Connected)
            {
                Thread.Sleep(15);
                server.PollEvents();
                client.PollEvents();
            }

            Assert.That(clientServerPeer.ConnectionState, Is.EqualTo(ConnectionState.Connected));
            Assert.That(server.ConnectedPeersCount, Is.EqualTo(1));

            ManagerStack.ClientListener(1).PeerDisconnectedEvent += (peer, info) =>
            {
                Assert.That(peer, Is.EqualTo(clientServerPeer));
                Assert.That(info.Reason, Is.EqualTo(DisconnectReason.Timeout));
            };

            server.Stop();

            Assert.That(server.ConnectedPeersCount, Is.EqualTo(0));
            while (client.ConnectedPeersCount == 1)
            {
                Thread.Sleep(15);
            }
        }

        [Test]
        public void ReconnectTest()
        {
            var server = ManagerStack.Server(1);
            var client = ManagerStack.Client(1);
            int connectCount = 0;
            bool reconnected = false;
            ManagerStack.ServerListener(1).PeerConnectedEvent += peer =>
            {
                if (connectCount == 0)
                {
                    byte[] data = {1,2,3,4,5,6,7,8,9};
                    for (int i = 0; i < 1000; i++)
                    {
                        peer.Send(data, DeliveryMethod.ReliableOrdered);
                    }
                }
                connectCount++;
            };

            client.Stop();
            client.Start(ReconnectPort);
            client.Connect("127.0.0.1", DefaultPort, DefaultAppKey);

            while (connectCount < 2)
            {
                if (connectCount == 1 && !reconnected)
                {
                    client.Stop();
                    Thread.Sleep(500);
                    client.Start(ReconnectPort);
                    client.Connect("127.0.0.1", DefaultPort, DefaultAppKey);
                    reconnected = true;
                }
                client.PollEvents();
                server.PollEvents();
                Thread.Sleep(15);
            }
            Assert.That(connectCount, Is.EqualTo(2));
        }

        [Test]
        public void RejectTest()
        {
            var server = ManagerStack.Server(1);
            var client = ManagerStack.Client(1);
            bool rejectReceived = false;

            ManagerStack.ServerListener(1).ClearConnectionRequestEvent();
            ManagerStack.ServerListener(1).ConnectionRequestEvent += request =>
            {
                request.Reject(Encoding.UTF8.GetBytes("reject_test"));
            };
            ManagerStack.ClientListener(1).PeerDisconnectedEvent += (peer, info) =>
                {
                    Assert.That(info.Reason, Is.EqualTo(DisconnectReason.ConnectionRejected));
                    Assert.That(Encoding.UTF8.GetString(info.AdditionalData.GetRemainingBytes()), Is.EqualTo("reject_test"));
                    rejectReceived = true;
                };

            client.Connect("127.0.0.1", DefaultPort, DefaultAppKey);

            while (!rejectReceived)
            {
                client.PollEvents();
                server.PollEvents();
                Thread.Sleep(15);
            }

            Assert.That(server.ConnectedPeersCount, Is.EqualTo(0));
            Assert.That(client.ConnectedPeersCount, Is.EqualTo(0));
        }

        [Test]
        public void RejectForceTest()
        {
            var server = ManagerStack.Server(1);
            var client = ManagerStack.Client(1);
            bool rejectReceived = false;

            ManagerStack.ServerListener(1).ClearConnectionRequestEvent();
            ManagerStack.ServerListener(1).ConnectionRequestEvent += request =>
            {
                request.RejectForce(Encoding.UTF8.GetBytes("reject_test"));
            };
            ManagerStack.ClientListener(1).PeerDisconnectedEvent += (peer, info) =>
            {
                Assert.That(info.Reason, Is.EqualTo(DisconnectReason.ConnectionRejected));
                Assert.That(Encoding.UTF8.GetString(info.AdditionalData.GetRemainingBytes()), Is.EqualTo("reject_test"));
                rejectReceived = true;
            };

            client.Connect("127.0.0.1", DefaultPort, DefaultAppKey);

            while (!rejectReceived)
            {
                client.PollEvents();
                server.PollEvents();
                Thread.Sleep(15);
            }

            Assert.That(server.ConnectedPeersCount, Is.EqualTo(0));
            Assert.That(client.ConnectedPeersCount, Is.EqualTo(0));
        }

        [Test, CancelAfter(10000)]
        public void NetPeerDisconnectAll()
        {
            var client = ManagerStack.Client(1);
            var client2 = ManagerStack.Client(2);
            var server = ManagerStack.Server(1);

            var clientServerPeer = client.Connect("127.0.0.1", DefaultPort, DefaultAppKey);
            client2.Connect("127.0.0.1", DefaultPort, DefaultAppKey);

            while (clientServerPeer.ConnectionState != ConnectionState.Connected)
            {
                Thread.Sleep(15);
                server.PollEvents();
                client.PollEvents();
                client2.PollEvents();
            }

            Assert.That(clientServerPeer.ConnectionState, Is.EqualTo(ConnectionState.Connected));
            Assert.That(server.GetPeersCount(ConnectionState.Connected), Is.EqualTo(2));

            ManagerStack.ClientListener(1).PeerDisconnectedEvent += (peer, info) =>
            {
                byte[] bytes = info.AdditionalData.GetRemainingBytes();
                Assert.That(bytes, Is.EqualTo(new byte[] { 1, 2, 3, 4 }).AsCollection);
                Assert.That(peer, Is.EqualTo(clientServerPeer));
                Assert.That(info.Reason, Is.EqualTo(DisconnectReason.RemoteConnectionClose));
            };

            server.DisconnectAll(new byte[]{1, 2, 3, 4}, 0, 4);

            Assert.That(server.GetPeersCount(ConnectionState.Connected), Is.EqualTo(0));

            while (client.GetPeersCount(ConnectionState.Connected) != 0)
            {
                Thread.Sleep(15);
                client.PollEvents();
                server.PollEvents();
            }

            //Wait for client 'ShutdownOk' response
            Thread.Sleep(100);

            Assert.That(server.ConnectedPeersCount, Is.EqualTo(0));
            Assert.That(clientServerPeer.ConnectionState, Is.EqualTo(ConnectionState.Disconnected));
        }

        [Test, CancelAfter(TestTimeout)]
        public void DisconnectFromServerTest()
        {
            var server = ManagerStack.Server(1);
            var client = ManagerStack.Client(1);
            var clientDisconnected = false;
            var serverDisconnected = false;
            ManagerStack.ClientListener(1).PeerDisconnectedEvent += (peer, info) => { clientDisconnected = true; };
            ManagerStack.ServerListener(1).PeerDisconnectedEvent += (peer, info) => { serverDisconnected = true; };

            client.Connect("127.0.0.1", DefaultPort, DefaultAppKey);
            while (server.ConnectedPeersCount != 1)
            {
                Thread.Sleep(15);
                server.PollEvents();
            }

            server.DisconnectPeer(server.FirstPeer);

            while (!(clientDisconnected && serverDisconnected))
            {
                Thread.Sleep(15);
                client.PollEvents();
                server.PollEvents();
            }

            Assert.That(clientDisconnected, Is.True);
            Assert.That(serverDisconnected, Is.True);
            Assert.That(server.ConnectedPeersCount, Is.EqualTo(0));
            Assert.That(client.ConnectedPeersCount, Is.EqualTo(0));
        }

        [Test, CancelAfter(5000)]
        public void EncryptTest()
        {
            var srvListener = new EventBasedLiteNetListener();
            var cliListener = new EventBasedLiteNetListener();
            var srv = new LiteNetManager(srvListener, new XorEncryptLayer("secret_key"));
            var cli = new LiteNetManager(cliListener, new XorEncryptLayer("secret_key"));
            srv.Start(DefaultPort + 1);
            cli.Start();

            srvListener.ConnectionRequestEvent += request => { request.AcceptIfKey(DefaultAppKey); };
            cli.Connect("127.0.0.1", DefaultPort + 1, DefaultAppKey);

            while (srv.ConnectedPeersCount != 1)
            {
                Thread.Sleep(15);
                srv.PollEvents();
            }
            Thread.Sleep(200);
            Assert.That(srv.ConnectedPeersCount, Is.EqualTo(1));
            Assert.That(cli.ConnectedPeersCount, Is.EqualTo(1));
            cli.Stop();
            srv.Stop();
        }

        [Test, CancelAfter(5000)]
        public void ConnectAfterDisconnectWithSamePort()
        {
            var server = ManagerStack.Server(1);

            var listener = new EventBasedLiteNetListener();
            var client = new LiteNetManager(listener, new Crc32cLayer());
            Assert.That(client.Start(ReuseClientPort), Is.True);
            client.Connect("127.0.0.1", DefaultPort, DefaultAppKey);
            while (server.ConnectedPeersCount != 1)
            {
                Thread.Sleep(15);
                server.PollEvents();
            }
            client.Stop();

            var connected = false;
            listener.PeerConnectedEvent += (peer) =>
            {
                connected = true;
            };
            Assert.That(client.Start(ReuseClientPort), Is.True);
            client.Connect("127.0.0.1", DefaultPort, DefaultAppKey);

            while (!connected)
            {
                Thread.Sleep(15);
                server.PollEvents();
                client.PollEvents();
            }

            Assert.That(connected, Is.True);
            Assert.That(server.ConnectedPeersCount, Is.EqualTo(1));
            Assert.That(client.ConnectedPeersCount, Is.EqualTo(1));
            client.Stop();
        }

        [Test, CancelAfter(TestTimeout)]
        public void DisconnectFromClientTest()
        {
            var server = ManagerStack.Server(1);
            var client = ManagerStack.Client(1);
            var clientDisconnected = false;
            var serverDisconnected = false;

            ManagerStack.ClientListener(1).PeerDisconnectedEvent += (peer, info) =>
            {
                Assert.That(info.Reason, Is.EqualTo(DisconnectReason.DisconnectPeerCalled));
                Assert.That(client.ConnectedPeersCount, Is.EqualTo(0));
                clientDisconnected = true;
            };
            ManagerStack.ServerListener(1).PeerDisconnectedEvent += (peer, info) =>
            {
                Assert.That(info.Reason, Is.EqualTo(DisconnectReason.RemoteConnectionClose));
                serverDisconnected = true;
            };

            var serverPeer = client.Connect("127.0.0.1", DefaultPort, DefaultAppKey);
            while (server.ConnectedPeersCount != 1)
            {
                Thread.Sleep(15);
                server.PollEvents();
            }

            //User server peer from client
            serverPeer.Disconnect();

            while (!(clientDisconnected && serverDisconnected))
            {
                Thread.Sleep(15);
                client.PollEvents();
                server.PollEvents();
            }

            Assert.That(clientDisconnected, Is.True);
            Assert.That(serverDisconnected, Is.True);
            Assert.That(server.ConnectedPeersCount, Is.EqualTo(0));
            Assert.That(client.ConnectedPeersCount, Is.EqualTo(0));
        }

        [Test, CancelAfter(TestTimeout)]
        public void ConnectionByIpV6()
        {
            var server = ManagerStack.Server(1);
            var client = ManagerStack.Client(1);
            client.Connect("::1", DefaultPort, DefaultAppKey);

            while (server.ConnectedPeersCount != 1 || client.ConnectedPeersCount != 1)
            {
                Thread.Sleep(15);
                server.PollEvents();
            }

            Assert.That(server.ConnectedPeersCount, Is.EqualTo(1));
            Assert.That(client.ConnectedPeersCount, Is.EqualTo(1));
        }

        [Test, CancelAfter(10000)]
        public void DiscoveryBroadcastTest()
        {
            var server = ManagerStack.Server(1);
            var clientCount = 10;

            server.BroadcastReceiveEnabled = true;

            var writer = new NetDataWriter();
            writer.Put("Client request");

            ManagerStack.ServerListener(1).NetworkReceiveUnconnectedEvent += (point, reader, type) =>
            {
                if (type == UnconnectedMessageType.Broadcast)
                {
                    var serverWriter = new NetDataWriter();
                    serverWriter.Put("Server response");
                    server.SendUnconnectedMessage(serverWriter, point);
                }
            };

            for (ushort i = 1; i <= clientCount; i++)
            {
                var cache = i;
                ManagerStack.Client(i).UnconnectedMessagesEnabled = true;
                ManagerStack.ClientListener(i).NetworkReceiveUnconnectedEvent += (point, reader, type) =>
                {
                    if (point.AddressFamily == AddressFamily.InterNetworkV6)
                        return;
                    Assert.That(type, Is.EqualTo(UnconnectedMessageType.BasicMessage));
                    Assert.That(reader.GetString(), Is.EqualTo("Server response"));
                    ManagerStack.Client(cache).Connect(point, DefaultAppKey);
                };
            }

            ManagerStack.ClientForeach((i, manager, l) => manager.SendBroadcast(writer, DefaultPort));

            while (server.ConnectedPeersCount < clientCount)
            {
                server.PollEvents();
                ManagerStack.ClientForeach((i, manager, l) => manager.PollEvents());

                Thread.Sleep(15);
            }

            Assert.That(server.ConnectedPeersCount, Is.EqualTo(clientCount));
            ManagerStack.ClientForeach(
                (i, manager, l) =>
                {
                    Assert.That(manager.ConnectedPeersCount, Is.EqualTo(1));
                });
        }

        [Test]
        public void HelperManagerStackTest()
        {
            Assert.That(ManagerStack.Client(1), Is.SameAs(ManagerStack.Client(1)));
            Assert.That(ManagerStack.Client(1), Is.Not.SameAs(ManagerStack.Client(2)));
            Assert.That(ManagerStack.Client(2), Is.SameAs(ManagerStack.Client(2)));

            Assert.That(ManagerStack.Server(1), Is.SameAs(ManagerStack.Server(1)));
            Assert.That(ManagerStack.Server(1), Is.Not.SameAs(ManagerStack.Client(1)));
            Assert.That(ManagerStack.Server(1), Is.Not.SameAs(ManagerStack.Client(2)));
        }

        [Test, CancelAfter(TestTimeout)]
        public void ManualMode()
        {
            var serverListener = new EventBasedLiteNetListener();
            var server = new LiteNetManager(serverListener, new Crc32cLayer());

            serverListener.ConnectionRequestEvent += request => request.AcceptIfKey(DefaultAppKey);

            var client = ManagerStack.Client(1);
            Assert.That(server.StartInManualMode(DefaultPort), Is.True);

            client.Connect("127.0.0.1", DefaultPort, DefaultAppKey);

            while (server.ConnectedPeersCount != 1 || client.ConnectedPeersCount != 1)
            {
                Thread.Sleep(15);
                server.PollEvents();
                server.ManualUpdate(15);
            }

            Assert.That(server.ConnectedPeersCount, Is.EqualTo(1));
            Assert.That(client.ConnectedPeersCount, Is.EqualTo(1));
            server.Stop();
        }

        [Test, CancelAfter(TestTimeout)]
        public void ManualMode_EmptyDatagramDoesNotStallQueue()
        {
            const string payload = "manual-empty-datagram";
            bool received = false;
            var serverListener = new EventBasedLiteNetListener();
            var server = new LiteNetManager(serverListener)
            {
                UnconnectedMessagesEnabled = true
            };

            serverListener.NetworkReceiveUnconnectedEvent += (_, reader, type) =>
            {
                if (type != UnconnectedMessageType.BasicMessage)
                    return;
                received = Encoding.ASCII.GetString(reader.GetRemainingBytes()) == payload;
            };

            Assert.That(server.StartInManualMode(DefaultPort), Is.True);
            try
            {
                using var sender = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                var endpoint = new IPEndPoint(IPAddress.Loopback, DefaultPort);

                sender.SendTo(Array.Empty<byte>(), endpoint);
                sender.SendTo(CreateUnconnectedPacket(payload), endpoint);

                for (int i = 0; i < 40 && !received; i++)
                {
                    server.PollEvents();
                    server.ManualUpdate(15);
                    Thread.Sleep(15);
                }

                Assert.That(received, Is.True);
            }
            finally
            {
                server.Stop();
            }
        }

        [Test, CancelAfter(TestTimeout)]
        public void ManualMode_DroppedLayerPacketsDoNotBlockQueue()
        {
            const int maxPacketsPerPoll = 32;
            const int droppedPacketCount = maxPacketsPerPoll * 3;
            const string payload = "manual-layer-drop";
            bool received = false;

            var serverListener = new EventBasedLiteNetListener();
            var server = new LiteNetManager(serverListener, new Crc32cLayer())
            {
                MaxPacketPerManualReceive = maxPacketsPerPoll,
                UnconnectedMessagesEnabled = true
            };

            serverListener.NetworkReceiveUnconnectedEvent += (_, reader, type) =>
            {
                if (type != UnconnectedMessageType.BasicMessage)
                    return;
                received = Encoding.ASCII.GetString(reader.GetRemainingBytes()) == payload;
            };

            Assert.That(server.StartInManualMode(DefaultPort), Is.True);
            try
            {
                using var sender = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                var endpoint = new IPEndPoint(IPAddress.Loopback, DefaultPort);
                byte[] droppedPacket = CreateUnconnectedPacket("drop", addChecksum: true);
                droppedPacket[droppedPacket.Length - 1] ^= 0xFF;

                for (int i = 0; i < droppedPacketCount; i++)
                    sender.SendTo(droppedPacket, endpoint);

                sender.SendTo(CreateUnconnectedPacket(payload, addChecksum: true), endpoint);

                Thread.Sleep(15);

                for (int i = 0; i < 4 && !received; i++)
                {
                    server.PollEvents();
                    server.ManualUpdate(15);
                    Thread.Sleep(15);
                }

                Assert.That(received, Is.True);
            }
            finally
            {
                server.Stop();
            }
        }

        [Test, CancelAfter(TestTimeout)]
        public void SendRawDataToAll()
        {
            var clientCount = 10;

            var server = ManagerStack.Server(1);

            for (ushort i = 1; i <= clientCount; i++)
            {
                ManagerStack.Client(i).Connect("127.0.0.1", DefaultPort, DefaultAppKey);
            }

            while (server.ConnectedPeersCount < clientCount)
            {
                Thread.Sleep(15);
                server.PollEvents();
            }

            Assert.That(server.ConnectedPeersCount, Is.EqualTo(clientCount));
            Thread.Sleep(100);
            ManagerStack.ClientForeach((i, manager, l) => Assert.That(manager.ConnectedPeersCount, Is.EqualTo(1)));

            var dataStack = new Stack<byte[]>(clientCount);

            ManagerStack.ClientForeach(
                (i, manager, l) => l.NetworkReceiveEvent += (peer, reader, type) => dataStack.Push(reader.GetRemainingBytes()));

            var data = Encoding.Default.GetBytes("TextForTest");
            server.SendToAll(data, DeliveryMethod.ReliableUnordered);

            while (dataStack.Count < clientCount)
            {
                ManagerStack.ClientForeach((i, manager, l) => manager.PollEvents());

                Thread.Sleep(10);
            }

            Assert.That(dataStack.Count, Is.EqualTo(clientCount));

            Assert.That(server.ConnectedPeersCount, Is.EqualTo(clientCount));
            for (ushort i = 1; i <= clientCount; i++)
            {
                Assert.That(ManagerStack.Client(i).ConnectedPeersCount, Is.EqualTo(1));
                Assert.That(data, Is.EqualTo(dataStack.Pop()).AsCollection);
            }
        }

        private static byte[] CreateUnconnectedPacket(string payload, bool addChecksum = false)
        {
            byte[] payloadBytes = Encoding.ASCII.GetBytes(payload);
            int headerSize = 1;
            int packetSize = headerSize + payloadBytes.Length + (addChecksum ? CRC32C.ChecksumSize : 0);
            byte[] packet = new byte[packetSize];
            packet[0] = 9; // PacketProperty.UnconnectedMessage
            Buffer.BlockCopy(payloadBytes, 0, packet, headerSize, payloadBytes.Length);

            if (addChecksum)
            {
                uint checksum = CRC32C.Compute(packet, 0, headerSize + payloadBytes.Length);
                FastBitConverter.GetBytes(packet, headerSize + payloadBytes.Length, checksum);
            }

            return packet;
        }
    }
}
