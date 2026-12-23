using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using LiteNetLib.Layers;
using LiteNetLib.Tests.TestUtility;

using NUnit.Framework;

namespace LiteNetLib.Tests
{
    [TestFixture]
    [Category("Communication")]
    public class NativeSocketTest
    {
        const int TestTimeout = 4000;
        private const string AppKey = "test_server";
        private static readonly int Port = TestPorts.ForFramework(9050);

        [SetUp]
        public void Init()
        {
            NetDebug.Logger = new LibErrorChecker();
        }

        [Test, CancelAfter(TestTimeout)]
        public void NativeSockets_ReceiveThreadSurvivesSignals()
        {
            Assume.That(OperatingSystem.IsLinux(), "signals are sent to the receive thread with tgkill");

            var serverListener = new EventBasedNetListener();
            var server = new NetManager(serverListener, new Crc32cLayer()) { UseNativeSockets = true, IPv6Enabled = false };
            var client = new NetManager(new EventBasedNetListener(), new Crc32cLayer());
            serverListener.ConnectionRequestEvent += request => request.AcceptIfKey(AppKey);

            try
            {
                Assert.That(server.Start(Port), Is.True);
                //looked up before the client starts, so only the server's receive thread exists
                var receiveThreads = FindThreads("ReceiveThread(");
                Assert.That(receiveThreads, Is.Not.Empty);

                //SIGRTMIN is what the .NET runtime uses to suspend threads, so it has a handler
                int signal = __libc_current_sigrtmin();
                for (int i = 0; i < 20; i++)
                {
                    foreach (int threadId in receiveThreads)
                        tgkill(Environment.ProcessId, threadId, signal);
                    Thread.Sleep(5);
                }

                Assert.That(client.Start(), Is.True);
                var cancellationToken = TestContext.CurrentContext.CancellationToken;
                client.Connect("127.0.0.1", Port, AppKey);
                while (server.ConnectedPeersCount != 1 || client.ConnectedPeersCount != 1)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    Thread.Sleep(15);
                    server.PollEvents();
                }
            }
            finally
            {
                client.Stop();
                server.Stop();
            }
        }

        private static List<int> FindThreads(string namePrefix)
        {
            var result = new List<int>();
            foreach (var task in Directory.GetDirectories("/proc/self/task"))
            {
                try
                {
                    if (File.ReadAllText(Path.Combine(task, "comm")).StartsWith(namePrefix, StringComparison.Ordinal))
                        result.Add(int.Parse(Path.GetFileName(task)));
                }
                catch (IOException)
                {
                    //thread has exited
                }
            }
            return result;
        }

        [DllImport("libc", SetLastError = true)]
        private static extern int tgkill(int processId, int threadId, int signal);

        [DllImport("libc")]
        private static extern int __libc_current_sigrtmin();
    }
}
