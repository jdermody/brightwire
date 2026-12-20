using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using AwesomeAssertions;
using BrightData;
using BrightData.Types;
using Xunit;

namespace BrightData.UnitTests
{
    public class MetaDataTests
    {
        enum TestLevel
        {
            Low = 1,
            High = 9
        }

        sealed class MetaDataHolder : IHaveMetaData
        {
            public MetaData MetaData { get; } = new();
        }

        static MetaData RoundTrip(MetaData metaData)
        {
            using var stream = new MemoryStream();
            using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
                metaData.WriteTo(writer);
            stream.Position = 0;
            using var reader = new BinaryReader(stream, Encoding.UTF8, true);
            return new MetaData(reader);
        }

        [Fact]
        public void SetGetHasRemove()
        {
            var metaData = new MetaData();
            metaData.Has("x").Should().BeFalse();
            metaData.Set("x", 42);
            metaData.Has("x").Should().BeTrue();
            metaData.Get("x").Should().Be(42);
            metaData.Get<int>("x", 0).Should().Be(42);
            metaData.Get<int>("missing", 7).Should().Be(7);
            metaData.Remove("x");
            metaData.Has("x").Should().BeFalse();
            metaData.Get("x").Should().BeNull();
        }

        [Fact]
        public void ResettingAKeyDoesNotReorderIt()
        {
            var metaData = new MetaData();
            metaData.Set("a", 1);
            metaData.Set("b", 2);
            metaData.Set("a", 3);
            metaData.AllKeys.Should().Equal("a", "b");
            metaData.Get("a").Should().Be(3);
        }

        [Fact]
        public void RemoveDropsKeyFromOrdering()
        {
            var metaData = new MetaData();
            metaData.Set("a", 1);
            metaData.Set("b", 2);
            metaData.Remove("a");
            metaData.AllKeys.Should().Equal("b");
            metaData.GetNonEmpty().Select(i => i.Name).Should().Equal("b");
        }

        [Fact]
        public void CopyConstructorWithNoKeysCopiesEverything()
        {
            var source = new MetaData();
            source.Set("a", 1);
            source.Set("b", "two");
            var copy = new MetaData(source);
            copy.AllKeys.Should().Equal("a", "b");
            copy.Get("a").Should().Be(1);
            copy.Get("b").Should().Be("two");

            // the copy must be independent of the source
            copy.Set("a", 99);
            source.Get("a").Should().Be(1);
        }

        [Fact]
        public void CopyConstructorWithKeysCopiesSubsetInSourceOrder()
        {
            var source = new MetaData();
            source.Set("a", 1);
            source.Set("b", 2);
            source.Set("c", 3);
            var copy = new MetaData(source, "c", "a");
            copy.Get<int>("a", 0).Should().Be(1);
            copy.Get<int>("c", 0).Should().Be(3);
            copy.Has("b").Should().BeFalse();
            copy.AllKeys.Should().Equal("a", "c");
        }

        [Fact]
        public void CopyConstructorFromIHaveMetaData()
        {
            var holder = new MetaDataHolder();
            holder.MetaData.Set("x", 5);
            new MetaData(holder).Get<int>("x", 0).Should().Be(5);
            new MetaData(holder, "x").Get<int>("x", 0).Should().Be(5);
            new MetaData(holder, "missing").Has("missing").Should().BeFalse();
        }

        [Fact]
        public void CopyToLeavesTargetKeysAbsentFromSourceUntouched()
        {
            var source = new MetaData();
            source.Set("shared", 1);
            var target = new MetaData();
            target.Set("targetOnly", 99);
            target.Set("shared", 0);

            // naming a key that only the target holds must not throw or clobber it -
            // the source is checked first, so missing keys are simply skipped
            source.CopyTo(target, "targetOnly", "shared", "absent");
            target.Get<int>("targetOnly", 0).Should().Be(99);
            target.Get<int>("shared", 0).Should().Be(1);
            target.Has("absent").Should().BeFalse();

            // the same must hold for a full copy
            source.CopyTo(target);
            target.Get<int>("targetOnly", 0).Should().Be(99);
        }

        [Fact]
        public void CopyToWithKeysOverwritesAndAppends()
        {
            var source = new MetaData();
            source.Set("a", 1);
            source.Set("b", 2);
            var target = new MetaData();
            target.Set("a", 0);
            source.CopyTo(target, "b", "a");
            target.Get<int>("a", 0).Should().Be(1);
            target.Get<int>("b", 0).Should().Be(2);
            target.AllKeys.Should().Equal("a", "b");
        }

        [Fact]
        public void CloneIsIndependent()
        {
            var source = new MetaData();
            source.Set("a", 1);
            var clone = source.Clone();
            clone.Set("a", 2);
            clone.Set("b", 3);
            source.Get<int>("a", 0).Should().Be(1);
            source.Has("b").Should().BeFalse();
            clone.Get<int>("b", 0).Should().Be(3);
        }

        [Fact]
        public void GetOrThrowReturnsValueAndNamesMissingKeys()
        {
            var metaData = new MetaData();
            metaData.Set("x", 7);
            metaData.GetOrThrow<int>("x").Should().Be(7);
            var act = () => metaData.GetOrThrow<int>("missing");
            act.Should().Throw<KeyNotFoundException>().Which.Message.Should().Contain("missing");
        }

        [Fact]
        public void GetNullableSemantics()
        {
            var metaData = new MetaData();
            metaData.Set("s", "text");
            metaData.GetNullable<string>("s").Should().Be("text");
            metaData.GetNullable<string>("missing").Should().BeNull();
            metaData.GetNullableValue<int>("missing").Should().BeNull();
            metaData.Set("i", 5);
            metaData.GetNullableValue<int>("i").Should().Be(5);
        }

        [Fact]
        public void TypedGettersCastRatherThanConvert()
        {
            var metaData = new MetaData();
            metaData.Set("i", 5);
            var act = () => metaData.Get<long>("i", 0L);
            act.Should().Throw<InvalidCastException>();
        }

        [Fact]
        public void SettingNullRemovesValue()
        {
            var metaData = new MetaData();
            metaData.Set("x", "value");
            metaData.Set<string>("x", null!);
            metaData.Has("x").Should().BeFalse();
            metaData.Get("x").Should().BeNull();

            // setting null on a key that was never set must not create one
            metaData.Set<string>("never", null!);
            metaData.Has("never").Should().BeFalse();

            // the store must remain printable and serialisable
            metaData.Set("real", 1);
            var loaded = RoundTrip(metaData);
            loaded.Has("x").Should().BeFalse();
            loaded.Get<int>("real", 0).Should().Be(1);
            metaData.AsXml.Should().Be("<metadata><item name=\"real\" type=\"System.Int32\">1</item></metadata>");
        }

        [Fact]
        public void BinaryRoundTripPreservesConvertibleTypes()
        {
            var dateTimeUtc = new DateTime(2020, 6, 15, 12, 34, 56, 789, DateTimeKind.Utc);
            var dateTimeLocal = new DateTime(2021, 1, 2, 3, 4, 5, DateTimeKind.Local);
            var metaData = new MetaData();
            metaData.Set("b", true);
            metaData.Set("by", (byte)200);
            metaData.Set("s", (short)-300);
            metaData.Set("i", -123456);
            metaData.Set("l", long.MinValue);
            metaData.Set("ub", byte.MaxValue);
            metaData.Set("us", ushort.MaxValue);
            metaData.Set("ui", uint.MaxValue);
            metaData.Set("ul", ulong.MaxValue);
            metaData.Set("f", 3.14159265f);
            metaData.Set("d", 0.1);
            metaData.Set("dec", 123.456m);
            metaData.Set("ch", 'x');
            metaData.Set("str", "hello, world");
            metaData.Set("dtUtc", dateTimeUtc);
            metaData.Set("dtLocal", dateTimeLocal);

            var loaded = RoundTrip(metaData);
            loaded.Get("b").Should().Be(true);
            loaded.Get("by").Should().Be((byte)200);
            loaded.Get("s").Should().Be((short)-300);
            loaded.Get("i").Should().Be(-123456);
            loaded.Get("l").Should().Be(long.MinValue);
            loaded.Get("ub").Should().Be(byte.MaxValue);
            loaded.Get("us").Should().Be(ushort.MaxValue);
            loaded.Get("ui").Should().Be(uint.MaxValue);
            loaded.Get("ul").Should().Be(ulong.MaxValue);
            loaded.Get("f").Should().Be(3.14159265f);
            loaded.Get("d").Should().Be(0.1);
            loaded.Get("dec").Should().Be(123.456m);
            loaded.Get("ch").Should().Be('x');
            loaded.Get("str").Should().Be("hello, world");
            loaded.Get("dtUtc").Should().Be(dateTimeUtc);
            loaded.GetNullableValue<DateTime>("dtUtc")!.Value.Kind.Should().Be(DateTimeKind.Utc);
            loaded.Get("dtLocal").Should().Be(dateTimeLocal);
            loaded.GetNullableValue<DateTime>("dtLocal")!.Value.Kind.Should().Be(DateTimeKind.Local);
            loaded.AllKeys.Should().Equal(metaData.AllKeys);
        }

        [Fact]
        public void BinaryRoundTripIsCultureInvariant()
        {
            // the bug being guarded against: values written under one culture and read
            // under another (write de-DE, read en-US and vice versa) must still round-trip,
            // because WriteTo emits invariant strings and ReadFrom parses them invariantly
            var original = CultureInfo.CurrentCulture;
            var deDE = CultureInfo.GetCultureInfo("de-DE");
            var enUS = CultureInfo.GetCultureInfo("en-US");
            try
            {
                // write under de-DE (comma decimal separator), read under en-US
                CultureInfo.CurrentCulture = deDE;
                var written = new MetaData();
                written.Set("d", 1.5);
                written.Set("f", 2.25f);
                written.Set("dec", 1234.5m);
                written.Set("dt", new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Unspecified));

                using var stream = new MemoryStream();
                using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
                    written.WriteTo(writer);
                stream.Position = 0;

                CultureInfo.CurrentCulture = enUS;
                using var reader = new BinaryReader(stream, Encoding.UTF8, true);
                var loaded = new MetaData(reader);
                loaded.Get("d").Should().Be(1.5);
                loaded.Get("f").Should().Be(2.25f);
                loaded.Get("dec").Should().Be(1234.5m);
                loaded.Get("dt").Should().Be(new DateTime(2020, 1, 2, 3, 4, 5));

                // and the reverse direction: write en-US, read de-DE
                CultureInfo.CurrentCulture = enUS;
                var written2 = new MetaData();
                written2.Set("d", 0.25);
                written2.Set("f", 0.5f);

                using var stream2 = new MemoryStream();
                using (var writer = new BinaryWriter(stream2, Encoding.UTF8, true))
                    written2.WriteTo(writer);
                stream2.Position = 0;

                CultureInfo.CurrentCulture = deDE;
                using var reader2 = new BinaryReader(stream2, Encoding.UTF8, true);
                var loaded2 = new MetaData(reader2);
                loaded2.Get("d").Should().Be(0.25);
                loaded2.Get("f").Should().Be(0.5f);
            }
            finally
            {
                CultureInfo.CurrentCulture = original;
            }
        }

        [Fact]
        public void EnumValuesRoundTripAsUnderlyingType()
        {
            var metaData = new MetaData();
            metaData.Set("type", BrightDataType.Int);
            metaData.Set("level", TestLevel.High);

            var loaded = RoundTrip(metaData);

            // the enum is serialised as its underlying numeric value so it can be parsed back
            loaded.Get("type").Should().BeOfType<byte>();
            loaded.Get<byte>("type", 0).Should().Be((byte)BrightDataType.Int);
            loaded.Get<BrightDataType>("type", BrightDataType.Unknown).Should().Be(BrightDataType.Int);
            loaded.Get("level").Should().BeOfType<int>();
            loaded.Get<int>("level", 0).Should().Be((int)TestLevel.High);
        }

        [Fact]
        public void GetNonEmptyNormalisesEnums()
        {
            var metaData = new MetaData();
            metaData.Set("type", BrightDataType.Int);
            var item = metaData.GetNonEmpty().Single();
            item.Name.Should().Be("type");
            item.Value.Should().BeOfType<byte>();
            item.StringValue.Should().Be(((byte)BrightDataType.Int).ToString(CultureInfo.InvariantCulture));
        }

        [Fact]
        public void AsXmlWritesEnumUnderlyingTypeAndValue()
        {
            var metaData = new MetaData();
            metaData.Set("type", BrightDataType.Int);
            var xml = metaData.AsXml;
            xml.Should().Contain("System.Byte");
            xml.Should().Contain($">{(byte)BrightDataType.Int}<");
            // the enum name must not leak into the value position
            xml.Should().NotContain(">Int<");
        }

        [Fact]
        public void ReadFromRejectsCorruptValues()
        {
            using var stream = new MemoryStream();
            using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
            {
                writer.Write(1);
                writer.Write("bad");
                writer.Write((byte)TypeCode.Byte);
                writer.Write("not-a-number");
                writer.Flush();
            }
            stream.Position = 0;
            using var reader = new BinaryReader(stream, Encoding.UTF8, true);
            var metaData = new MetaData();
            var act = () => metaData.ReadFrom(reader);
            act.Should().Throw<InvalidDataException>().Which.Message.Should().Contain("bad");
        }

        [Fact]
        public void GetStringsWithPrefixReturnsInsertionOrder()
        {
            var metaData = new MetaData();
            metaData.Set("Freq:b", 1);
            metaData.Set("other", 2);
            metaData.Set("Freq:a", 3);
            metaData.GetStringsWithPrefix("Freq:").Should().Equal("Freq:b", "Freq:a");
            metaData.GetStringsWithPrefix("missing:").Should().BeEmpty();
        }

        [Fact]
        public void AllKeysCannotBeMutatedThroughTheReturnedSequence()
        {
            var metaData = new MetaData();
            metaData.Set("a", 1);
            var list = (IList<string>)metaData.AllKeys;
            var act = () => list.Add("b");
            act.Should().Throw<NotSupportedException>();
            metaData.Has("b").Should().BeFalse();
        }

        [Fact]
        public void GetNonEmptySkipsBlankValues()
        {
            var metaData = new MetaData();
            metaData.Set("blank", "   ");
            metaData.Set("empty", "");
            metaData.Set("real", "x");
            metaData.GetNonEmpty().Select(i => i.Name).Should().Equal("real");

            var loaded = RoundTrip(metaData);
            loaded.Has("blank").Should().BeFalse();
            loaded.Get("real").Should().Be("x");
        }

        [Fact]
        public void EmptyStoreRoundTrips()
        {
            var loaded = RoundTrip(new MetaData());
            loaded.AllKeys.Should().BeEmpty();
        }

        [Fact]
        public void ToStringFormatsKeyValuePairs()
        {
            var metaData = new MetaData();
            metaData.Set("a", 1);
            metaData.Set("b", "x");
            metaData.ToString().Should().Be("a: 1, b: x");
        }
    }
}