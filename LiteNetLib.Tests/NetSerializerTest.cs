using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using LiteNetLib.Utils;

using NUnit.Framework;

namespace LiteNetLib.Tests
{
    [TestFixture]
    [Category("Serializer")]
    public class NetSerializerTest
    {
        [SetUp]
        public void Init()
        {
            _samplePacket = new SamplePacket
            {
                SomeFloat = 3.42f,
                SomeIntArray = new[] { 6, 5, 4 },
                SomeString = "Test String",
                SomeGuid = Guid.NewGuid(),
                SomeVector2 = new SomeVector2(4, 5),
                SomeVectors = new[] { new SomeVector2(1, 2), new SomeVector2(3, 4) },
                SomeFastVector3 = new SomeFastVector3(0.21f, 100.25f, -400.0f),
                SomeFastVectors = new[] { new SomeFastVector3(1.0f, 2.0f, 3.0f), new SomeFastVector3(4.0f, 5.0f, 6.0f) },
                SomeEnum = TestEnum.B,
                SomeByteArray = new byte[] { 255, 1, 0 },
                TestObj = new SampleNetSerializable { Value = 5 },
                TestArray = new[] { new SampleNetSerializable { Value = 6 }, new SampleNetSerializable { Value = 15 } },
                SampleClassArray = new[]
                    { FillTestArray(new SampleClass { Value = 6, TestEnum = TestEnum.C }), FillTestArray(new SampleClass { Value = 15, TestEnum = TestEnum.B }) },
                SampleClassList = new List<SampleClass>
                    { FillTestArray(new SampleClass { Value = 1 }), FillTestArray(new SampleClass { Value = 5 }) },
                VectorList = new List<SomeVector2> { new SomeVector2(-1, -2), new SomeVector2(700, 800) },
                FastVectorList = new List<SomeFastVector3> { new SomeFastVector3(-100.0f, -200.0f, -300.0f), new SomeFastVector3(100.0f, 200.0f, 300.0f) },
                IgnoreMe = 1337
            };

            _packetProcessor = new NetPacketProcessor();
            _packetProcessor.RegisterNestedType<SampleNetSerializable>();
            _packetProcessor.RegisterNestedType(() => new SampleClass());
            _packetProcessor.RegisterNestedType(SomeVector2.Serialize, SomeVector2.Deserialize);
            _packetProcessor.RegisterNestedType(SomeFastVector3.Serialize, SomeFastVector3.Deserialize);
        }

        private SamplePacket _samplePacket;
        private NetPacketProcessor _packetProcessor;

        private struct SomeVector2
        {
            public int X;
            public int Y;

            public SomeVector2(int x, int y)
            {
                X = x;
                Y = y;
            }

            public static void Serialize(NetDataWriter writer, SomeVector2 vector)
            {
                writer.Put(vector.X);
                writer.Put(vector.Y);
            }

            public static SomeVector2 Deserialize(NetDataReader reader)
            {
                var res = new SomeVector2();
                res.X = reader.GetInt();
                res.Y = reader.GetInt();
                return res;
            }
        }

        private readonly struct SomeFastVector3
        {
            public readonly float X;
            public readonly float Y;
            public readonly float Z;

            public SomeFastVector3(float x, float y, float z)
            {
                X = x;
                Y = y;
                Z = z;
            }

            public static void Serialize(NetDataWriter writer, SomeFastVector3 vector)
            {
                writer.PutUnmanaged(vector);
            }

            public static SomeFastVector3 Deserialize(NetDataReader reader)
            {
                return reader.GetUnmanaged<SomeFastVector3>();
            }
        }

        private struct SampleNetSerializable : INetSerializable
        {
            public int Value;

            public void Serialize(NetDataWriter writer)
            {
                writer.Put(Value);
            }

            public void Deserialize(NetDataReader reader)
            {
                Value = reader.GetInt();
            }
        }

        private class SampleClass : INetSerializable
        {
            public int Value;
            public ChildClass[] TestArray = Array.Empty<ChildClass>();
            public TestEnum TestEnum;

            public void Serialize(NetDataWriter writer)
            {
                writer.Put(Value);
                writer.PutArray(TestArray);
                writer.PutEnum(TestEnum);
            }

            public void Deserialize(NetDataReader reader)
            {
                Value = reader.GetInt();
                TestArray = reader.GetArray<ChildClass>();
                TestEnum = reader.GetEnum<TestEnum>();
            }

            public override bool Equals(object obj)
            {
                var other = (SampleClass)obj;
                return other.Value == Value && (TestArray is null && other.TestArray is null || TestArray != null &&
                    other.TestArray != null && TestArray.SequenceEqual(other.TestArray)) && other.TestEnum == TestEnum;
            }

            public override int GetHashCode()
            {
                return base.GetHashCode();
            }
        }

        private class ChildClass : INetSerializable
        {
            public int Value;

            public void Serialize(NetDataWriter writer)
            {
                writer.Put(Value);
            }

            public void Deserialize(NetDataReader reader)
            {
                Value = reader.GetInt();
            }

            public override bool Equals(object obj)
            {
                return ((ChildClass)obj).Value == Value;
            }

            public override int GetHashCode()
            {
                return Value.GetHashCode();
            }
        }

        private enum TestEnum
        {
            A = 1,
            B = 7,
            C = 13
        }

        private class SamplePacket
        {
            public string EmptyString { get; set; }
            public float SomeFloat { get; set; }
            public int[] SomeIntArray { get; set; }
            public byte[] SomeByteArray { get; set; }
            public string SomeString { get; set; }
            public Guid SomeGuid { get; set; }
            public SomeVector2 SomeVector2 { get; set; }
            public SomeVector2[] SomeVectors { get; set; }
            public SomeFastVector3 SomeFastVector3 { get; set; }
            public SomeFastVector3[] SomeFastVectors { get; set; }
            public TestEnum SomeEnum { get; set; }
            public SampleNetSerializable TestObj { get; set; }
            public SampleNetSerializable[] TestArray { get; set; }
            public SampleClass[] SampleClassArray { get; set; }
            public List<SampleClass> SampleClassList { get; set; }
            public List<SomeVector2> VectorList { get; set; }
            public List<SomeFastVector3> FastVectorList { get; set; }
            [IgnoreDataMember]
            public int IgnoreMe { get; set; }
        }

        private struct OptionalValue : INetSerializable
        {
            public bool HasValue;
            public int Value;

            public void Serialize(NetDataWriter writer)
            {
                writer.Put(HasValue);
                if (HasValue)
                    writer.Put(Value);
            }

            public void Deserialize(NetDataReader reader)
            {
                HasValue = reader.GetBool();
                if (HasValue)
                    Value = reader.GetInt();
            }
        }

        private class OptionalValuePacket
        {
            public OptionalValue Optional { get; set; }
        }

        private class NestedClassPacket
        {
            public SampleClass Nested { get; set; }
            public SampleClass[] NestedArray { get; set; }
            public List<SampleClass> NestedList { get; set; }
            public int After { get; set; }
        }

        private static bool AreSame(string s1, string s2)
        {
            if (string.IsNullOrEmpty(s1) && string.IsNullOrEmpty(s2))
            {
                return true;
            }
            return s1 == s2;
        }

        private static SampleClass FillTestArray(SampleClass obj)
        {
            var random = new Random();
            obj.TestArray = new ChildClass[random.Next(10)];
            for (int i = 0; i < obj.TestArray.Length; i++)
                obj.TestArray[i] = new ChildClass { Value = random.Next() };
            return obj;
        }

        [Test, MaxTime(2000)]
        public void CustomPackageTest()
        {
            var writer = new NetDataWriter();
            _packetProcessor.Write(writer, _samplePacket);

            var reader = new NetDataReader(writer);
            SamplePacket readPackage = null;

            _packetProcessor.SubscribeReusable<SamplePacket>(
                packet =>
                {
                    readPackage = packet;
                });

            _packetProcessor.ReadAllPackets(reader);

            Assert.That(readPackage, Is.Not.Null);
            Assert.That(AreSame(_samplePacket.EmptyString, readPackage.EmptyString), Is.True);
            Assert.That(readPackage.SomeFloat, Is.EqualTo(_samplePacket.SomeFloat));
            Assert.That(readPackage.SomeIntArray, Is.EqualTo(_samplePacket.SomeIntArray).AsCollection);
            Assert.That(AreSame(_samplePacket.SomeString, readPackage.SomeString), Is.True);
            Assert.That(readPackage.SomeGuid, Is.EqualTo(_samplePacket.SomeGuid));
            Assert.That(readPackage.SomeVector2, Is.EqualTo(_samplePacket.SomeVector2));
            Assert.That(readPackage.SomeVectors, Is.EqualTo(_samplePacket.SomeVectors).AsCollection);
            Assert.That(readPackage.SomeFastVector3, Is.EqualTo(_samplePacket.SomeFastVector3));
            Assert.That(readPackage.SomeFastVectors, Is.EqualTo(_samplePacket.SomeFastVectors).AsCollection);
            Assert.That(readPackage.SomeEnum, Is.EqualTo(_samplePacket.SomeEnum));
            Assert.That(readPackage.TestObj.Value, Is.EqualTo(_samplePacket.TestObj.Value));
            Assert.That(readPackage.TestArray, Is.EqualTo(_samplePacket.TestArray).AsCollection);
            Assert.That(readPackage.SomeByteArray, Is.EqualTo(_samplePacket.SomeByteArray).AsCollection);
            Assert.That(readPackage.SampleClassArray, Is.EqualTo(_samplePacket.SampleClassArray).AsCollection);
            Assert.That(readPackage.IgnoreMe, Is.EqualTo(0)); // expect 0 because it should be ignored
            Assert.That(readPackage.SampleClassList, Is.EqualTo(_samplePacket.SampleClassList).AsCollection);
            Assert.That(readPackage.VectorList, Is.EqualTo(_samplePacket.VectorList).AsCollection);
            Assert.That(readPackage.FastVectorList, Is.EqualTo(_samplePacket.FastVectorList).AsCollection);

            //remove test
            _samplePacket.SampleClassList.RemoveAt(0);
            _samplePacket.SampleClassArray = new []{new SampleClass {Value = 1}};
            _samplePacket.VectorList.RemoveAt(0);
            _samplePacket.FastVectorList.RemoveAt(0);

            writer.Reset();
            _packetProcessor.Write(writer, _samplePacket);
            reader.SetSource(writer);
            _packetProcessor.ReadAllPackets(reader);

            Assert.That(readPackage.SampleClassArray, Is.EqualTo(_samplePacket.SampleClassArray).AsCollection);
            Assert.That(readPackage.SampleClassList, Is.EqualTo(_samplePacket.SampleClassList).AsCollection);

            //add test
            _samplePacket.SampleClassList.Add(new SampleClass { Value = 152 });
            _samplePacket.SampleClassList.Add(new SampleClass { Value = 154 });
            _samplePacket.SampleClassArray = new[] { new SampleClass { Value = 1 }, new SampleClass { Value = 2 }, new SampleClass { Value = 3 } };
            _samplePacket.VectorList.Add(new SomeVector2(500,600));
            _samplePacket.FastVectorList.Add(new SomeFastVector3(500.0f, 600.0f, 700.0f));

            writer.Reset();
            _packetProcessor.Write(writer, _samplePacket);
            reader.SetSource(writer);
            _packetProcessor.ReadAllPackets(reader);

            Assert.That(readPackage.SampleClassArray, Is.EqualTo(_samplePacket.SampleClassArray).AsCollection);
            Assert.That(readPackage.SampleClassList, Is.EqualTo(_samplePacket.SampleClassList).AsCollection);

            //null list test
            _samplePacket.SampleClassList = null;
            _samplePacket.VectorList = null;

            writer.Reset();
            _packetProcessor.Write(writer, _samplePacket);
            reader.SetSource(writer);
            _packetProcessor.ReadAllPackets(reader);

            Assert.That(readPackage.SampleClassList, Is.Empty);
            Assert.That(readPackage.VectorList, Is.Empty);
            Assert.That(readPackage.FastVectorList, Is.EqualTo(_samplePacket.FastVectorList).AsCollection);

            //null last list test
            _samplePacket.FastVectorList = null;

            writer.Reset();
            _packetProcessor.Write(writer, _samplePacket);
            reader.SetSource(writer);
            _packetProcessor.ReadAllPackets(reader);

            Assert.That(readPackage.FastVectorList, Is.Empty);
        }

        [Test, MaxTime(2000)]
        public void NullArraysAreWrittenAsEmpty()
        {
            _samplePacket.SomeIntArray = null;
            _samplePacket.SomeVectors = null;
            _samplePacket.SomeFastVectors = null;
            _samplePacket.TestArray = null;
            _samplePacket.SampleClassArray = null;

            var writer = new NetDataWriter();
            _packetProcessor.Write(writer, _samplePacket);

            var reader = new NetDataReader(writer);
            SamplePacket readPackage = null;
            _packetProcessor.SubscribeReusable<SamplePacket>(packet => readPackage = packet);
            _packetProcessor.ReadAllPackets(reader);

            Assert.That(readPackage, Is.Not.Null);
            Assert.That(readPackage.SomeIntArray, Is.Empty);
            Assert.That(readPackage.SomeVectors, Is.Empty);
            Assert.That(readPackage.SomeFastVectors, Is.Empty);
            Assert.That(readPackage.TestArray, Is.Empty);
            Assert.That(readPackage.SampleClassArray, Is.Empty);
            Assert.That(readPackage.SampleClassList, Is.EqualTo(_samplePacket.SampleClassList).AsCollection);
            Assert.That(readPackage.FastVectorList, Is.EqualTo(_samplePacket.FastVectorList).AsCollection);
        }

        [Test]
        public void TooLongArraysAndListsThrow()
        {
            var writer = new NetDataWriter();

            _samplePacket.SomeVectors = new SomeVector2[ushort.MaxValue + 1];
            Assert.Throws<ArgumentOutOfRangeException>(() => _packetProcessor.Write(writer, _samplePacket));
            _samplePacket.SomeVectors = null;

            _samplePacket.SampleClassArray = new SampleClass[ushort.MaxValue + 1];
            Assert.Throws<ArgumentOutOfRangeException>(() => _packetProcessor.Write(writer, _samplePacket));
            _samplePacket.SampleClassArray = null;

            _samplePacket.VectorList = new List<SomeVector2>(new SomeVector2[ushort.MaxValue + 1]);
            Assert.Throws<ArgumentOutOfRangeException>(() => _packetProcessor.Write(writer, _samplePacket));
        }

        private NestedClassPacket WriteAndRead(NestedClassPacket packet)
        {
            var writer = new NetDataWriter();
            _packetProcessor.Write(writer, packet);

            var reader = new NetDataReader(writer);
            NestedClassPacket readPackage = null;
            _packetProcessor.SubscribeReusable<NestedClassPacket>(p => readPackage = p);
            _packetProcessor.ReadAllPackets(reader);
            return readPackage;
        }

        [Test, MaxTime(2000)]
        public void NullNestedClassIsWrittenAsNewInstance()
        {
            var readPackage = WriteAndRead(new NestedClassPacket
            {
                Nested = null,
                NestedArray = new[] { new SampleClass { Value = 3 } },
                NestedList = new List<SampleClass> { new SampleClass { Value = 4 } },
                After = 42
            });

            Assert.That(readPackage, Is.Not.Null);
            Assert.That(readPackage.Nested, Is.EqualTo(new SampleClass()));
            Assert.That(readPackage.NestedArray, Is.EqualTo(new[] { new SampleClass { Value = 3 } }).AsCollection);
            Assert.That(readPackage.NestedList, Is.EqualTo(new[] { new SampleClass { Value = 4 } }).AsCollection);
            Assert.That(readPackage.After, Is.EqualTo(42));
        }

        [Test, MaxTime(2000)]
        public void NullNestedClassElementsAreWrittenAsNewInstances()
        {
            var readPackage = WriteAndRead(new NestedClassPacket
            {
                Nested = new SampleClass { Value = 2 },
                NestedArray = new[] { null, new SampleClass { Value = 3 } },
                NestedList = new List<SampleClass> { new SampleClass { Value = 4 }, null },
                After = 42
            });

            Assert.That(readPackage, Is.Not.Null);
            Assert.That(readPackage.Nested, Is.EqualTo(new SampleClass { Value = 2 }));
            Assert.That(readPackage.NestedArray, Is.EqualTo(new[] { new SampleClass(), new SampleClass { Value = 3 } }).AsCollection);
            Assert.That(readPackage.NestedList, Is.EqualTo(new[] { new SampleClass { Value = 4 }, new SampleClass() }).AsCollection);
            Assert.That(readPackage.After, Is.EqualTo(42));
        }

        [Test, MaxTime(2000)]
        public void StructFieldIsReadIntoNewInstance()
        {
            _packetProcessor.RegisterNestedType<OptionalValue>();
            var writer = new NetDataWriter();
            _packetProcessor.Write(writer, new OptionalValuePacket { Optional = new OptionalValue { HasValue = true, Value = 42 } });
            _packetProcessor.Write(writer, new OptionalValuePacket());

            var reader = new NetDataReader(writer);
            var readPackets = new List<OptionalValue>();
            _packetProcessor.SubscribeReusable<OptionalValuePacket>(p => readPackets.Add(p.Optional));
            _packetProcessor.ReadAllPackets(reader);

            Assert.That(readPackets.Select(v => (v.HasValue, v.Value)), Is.EqualTo(new[] { (true, 42), (false, 0) }).AsCollection);
        }
    }
}
