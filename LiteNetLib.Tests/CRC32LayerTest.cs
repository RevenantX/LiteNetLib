using LiteNetLib.Layers;
using LiteNetLib.Utils;
using NUnit.Framework;
using System;
using System.Net;

namespace LiteNetLib.Tests
{
    [TestFixture]
    public class CRC32LayerTest
    {
        private Crc32cLayer _crc32Layer;
        private IPEndPoint _dummyEndpoint;

        [SetUp]
        public void Setup()
        {
            NetDebug.Logger = null;
            _crc32Layer = new Crc32cLayer();
            _dummyEndpoint = new IPEndPoint(IPAddress.Loopback, 23456);
        }

        [Test]
        public void ReturnsDataWithoutChecksum()
        {
            byte[] packet = GetTestPacketWithCrc();

            int length = packet.Length;
            _crc32Layer.ProcessInboundPacket(ref _dummyEndpoint, ref packet, ref length);

            Assert.That(length, Is.EqualTo(packet.Length - CRC32C.ChecksumSize));
        }

        [Test]
        public void ReturnsNilCountForBadChecksum()
        {
            byte[] packet = GetTestPacketWithCrc();

            //Fake a change to the data to cause data/crc missmatch
            packet[4] = 0;

            int length = packet.Length;
            _crc32Layer.ProcessInboundPacket(ref _dummyEndpoint, ref packet, ref length);

            Assert.That(length, Is.EqualTo(0));
        }

        [Test]
        public void ReturnsNilCountForTooShortMessage()
        {
            byte[] packet = new byte[2];

            int length = packet.Length;

            _crc32Layer.ProcessInboundPacket(ref _dummyEndpoint, ref packet, ref length);

            Assert.That(length, Is.EqualTo(0));
        }

        [Test]
        public void CanSendAndReceiveSameMessage()
        {
            byte[] message = GetTestMessageBytes();
            //Process outbound adds bytes, so we need a larger array
            byte[] package = new byte[message.Length + CRC32C.ChecksumSize];

            Buffer.BlockCopy(message, 0, package, 0, message.Length);

            int offset = 0;
            int length = message.Length;
            _crc32Layer.ProcessOutBoundPacket(ref _dummyEndpoint, ref package, ref offset, ref length);
            _crc32Layer.ProcessInboundPacket(ref _dummyEndpoint, ref package, ref length);
        }

        [Test]
        public void ProcessOutBoundPacketRespectsNonZeroOffset()
        {
            byte[] message = GetTestMessageBytes();
            const int initialOffset = 6;
            byte[] package = new byte[initialOffset + message.Length + CRC32C.ChecksumSize];
            for (int i = 0; i < initialOffset; i++)
                package[i] = 0xAA;

            Buffer.BlockCopy(message, 0, package, initialOffset, message.Length);

            int offset = initialOffset;
            int length = message.Length;
            _crc32Layer.ProcessOutBoundPacket(ref _dummyEndpoint, ref package, ref offset, ref length);

            Assert.That(offset, Is.EqualTo(initialOffset));
            Assert.That(length, Is.EqualTo(message.Length + CRC32C.ChecksumSize));
            for (int i = 0; i < initialOffset; i++)
                Assert.That(package[i], Is.EqualTo(0xAA));

            byte[] received = new byte[length];
            Buffer.BlockCopy(package, offset, received, 0, length);
            int receivedLength = length;
            _crc32Layer.ProcessInboundPacket(ref _dummyEndpoint, ref received, ref receivedLength);

            Assert.That(receivedLength, Is.EqualTo(message.Length));
            Assert.That(received.AsSpan(0, receivedLength).ToArray(), Is.EqualTo(message));
        }

        private static byte[] GetTestPacketWithCrc()
        {
            byte[] testMsg = GetTestMessageBytes();
            uint crc32 = CRC32C.Compute(testMsg, 0, testMsg.Length);

            byte[] packet = new byte[testMsg.Length + CRC32C.ChecksumSize];
            Buffer.BlockCopy(testMsg, 0, packet, 0, testMsg.Length);
            FastBitConverter.GetBytes(packet, testMsg.Length, crc32);
            return packet;
        }

        private static byte[] GetTestMessageBytes()
            => System.Text.Encoding.ASCII.GetBytes("This is a test string with some length");
    }
}
