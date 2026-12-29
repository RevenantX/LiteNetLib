using System.Net;
using NUnit.Framework;

namespace LiteNetLib.Tests
{
    [TestFixture]
    public class RejectedPeerTest
    {
        [Test]
        public void ChanneledPacketIsRecycledWhenPeerHasNoChannels()
        {
            var manager = new NetManager(new EventBasedNetListener());
            // Use the same constructor as NetManager.CreateRejectPeer.
            var peer = new NetPeer(manager, new IPEndPoint(IPAddress.Loopback, 0), 0);
            var packet = new NetPacket(PacketProperty.Channeled, 0);

            peer.ProcessChanneled(packet);

            Assert.That(manager.PoolCount, Is.EqualTo(1));
            Assert.That(manager.PoolGetPacket(packet.Size), Is.SameAs(packet));
        }
    }
}
