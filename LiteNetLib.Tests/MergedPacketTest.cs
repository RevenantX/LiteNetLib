using System;
using System.Collections.Generic;
using System.Net;
using LiteNetLib.Utils;
using NUnit.Framework;

namespace LiteNetLib.Tests
{
    [TestFixture]
    public class MergedPacketTest
    {
        private EventBasedLiteNetListener _listener;
        private LiteNetManager _manager;
        private LiteNetPeer _peer;

        [SetUp]
        public void SetUp()
        {
            _listener = new EventBasedLiteNetListener();
            _manager = new LiteNetManager(_listener) { AutoRecycle = true };
            _peer = new LiteNetPeer(_manager, new IPEndPoint(IPAddress.Loopback, 0), 0);
        }

        [Test]
        public void IncompleteLengthStopsAtPacketBoundary()
        {
            var packet = new NetPacket(PacketProperty.Merged, 1);
            _peer.ProcessPacket(packet);
            Assert.That(_manager.PoolCount, Is.EqualTo(1));
        }

        [Test]
        public void NestedMergeIsSkippedBeforeRentingAnotherPacket()
        {
            var child = new NetPacket(PacketProperty.Merged, 0) { ConnectionNumber = 1 };
            _peer.ProcessPacket(Merge(child));
            Assert.That(_manager.PoolCount, Is.EqualTo(1));
        }

        [Test]
        public void InvalidChildIsReturnedToPool()
        {
            var child = new NetPacket(NetConstants.HeaderSize) { Property = PacketProperty.Channeled };
            _peer.ProcessPacket(Merge(child));
            Assert.That(_manager.PoolCount, Is.EqualTo(2));
        }

        [Test]
        public void CompleteEntriesAreProcessedInOrder()
        {
            var received = new List<byte>();
            _listener.NetworkReceiveEvent += (_, reader, _) => received.Add(reader.GetByte());
            var first = new NetPacket(PacketProperty.Unreliable, 1);
            var second = new NetPacket(PacketProperty.Unreliable, 1);
            first.RawData[first.HeaderSize] = 1;
            second.RawData[second.HeaderSize] = 2;

            _peer.ProcessPacket(Merge(first, second));
            _manager.PollEvents();

            Assert.That(received, Is.EqualTo(new byte[] { 1, 2 }));
        }

        private static NetPacket Merge(params NetPacket[] children)
        {
            var writer = new NetDataWriter();
            foreach (var child in children)
            {
                writer.Put((ushort)child.Size);
                writer.Put(child.RawData, 0, child.Size);
            }
            var packet = new NetPacket(PacketProperty.Merged, writer.Length);
            writer.AsReadOnlySpan().CopyTo(packet.RawData.AsSpan(packet.HeaderSize));
            return packet;
        }
    }
}
