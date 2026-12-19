using System;
using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Runtime.ExceptionServices;
using AwesomeAssertions;
using BrightData;
using BrightData.Converter;
using Xunit;

namespace BrightData.UnitTests
{
    public class ConverterTests
    {
        [TypeConverter(typeof(DoublingConverter))]
        struct DoublingValue
        {
            public int Value;
        }

        class DoublingConverter : TypeConverter
        {
            public override bool CanConvertTo(ITypeDescriptorContext? context, Type? destinationType)
                => destinationType == typeof(double) || base.CanConvertTo(context, destinationType);

            public override object? ConvertTo(ITypeDescriptorContext? context, CultureInfo? culture, object? value, Type destinationType)
                => destinationType == typeof(double) && value is DoublingValue dv
                    ? (double)dv.Value * 2.0
                    : base.ConvertTo(context, culture, value, destinationType);
        }

        struct PlainValue
        {
            public int Value;
        }

        enum TestByteEnum : byte { Zero = 0, Three = 3 }

        enum TestIntEnum { None = 0, Five = 5 }

        static object? InvokeConvert(ICanConvert converter, object value)
        {
            var typed = typeof(ICanConvert<,>).MakeGenericType(converter.From, converter.To);
            try
            {
                return typed.GetMethod("Convert")!.Invoke(converter, new[] { value });
            }
            catch (TargetInvocationException ex)
            {
                ExceptionDispatchInfo.Capture(ex.InnerException!).Throw();
                throw;
            }
        }

        [Theory]
        [InlineData(typeof(sbyte))]
        [InlineData(typeof(byte))]
        [InlineData(typeof(short))]
        [InlineData(typeof(ushort))]
        [InlineData(typeof(int))]
        [InlineData(typeof(uint))]
        [InlineData(typeof(long))]
        [InlineData(typeof(ulong))]
        [InlineData(typeof(float))]
        [InlineData(typeof(double))]
        [InlineData(typeof(decimal))]
        public void ConvertToBooleanFactoryCoversNumericTypes(Type type)
        {
            var converter = StaticConverters.GetConverter(type, typeof(bool));
            converter.From.Should().Be(type);
            converter.To.Should().Be(typeof(bool));
            InvokeConvert(converter, Convert.ChangeType(0, type)).Should().Be(false);
            InvokeConvert(converter, Convert.ChangeType(1, type)).Should().Be(true);
        }

        [Fact]
        public void ConvertToBooleanNegativeIsTrue()
        {
            var sbyteConverter = StaticConverters.GetConverter(typeof(sbyte), typeof(bool));
            InvokeConvert(sbyteConverter, (sbyte)-1).Should().Be(true);
            var longConverter = StaticConverters.GetConverter(typeof(long), typeof(bool));
            InvokeConvert(longConverter, -1L).Should().Be(true);
        }

        [Fact]
        public void ConvertToBooleanDoubleSemantics()
        {
            var converter = new ConvertToBoolean<double>();
            converter.Convert(0.0).Should().BeFalse();
            converter.Convert(-0.0).Should().BeFalse();
            converter.Convert(0.5).Should().BeTrue();
            converter.Convert(-1.0).Should().BeTrue();
            converter.Convert(double.NaN).Should().BeTrue();
        }

        [Fact]
        public void ConvertToBooleanBoolSourceIsNop()
        {
            var converter = StaticConverters.GetConverter(typeof(bool), typeof(bool));
            converter.Should().BeOfType<NopConverter<bool>>();
            InvokeConvert(converter, true).Should().Be(true);
            InvokeConvert(converter, false).Should().Be(false);
        }

        [Fact]
        public void ConvertToBooleanUnsupportedSourceThrows()
        {
            ((Action)(() => StaticConverters.GetConverter(typeof(string), typeof(bool))))
                .Should().Throw<NotImplementedException>();
        }

        [Theory]
        [InlineData(2.5f, 2)]
        [InlineData(3.5f, 4)]
        [InlineData(2.6f, 3)]
        [InlineData(-2.5f, -2)]
        public void FloatToIntRoundsMidpointsToEven(float source, int expected)
        {
            var converter = StaticConverters.GetConverter(typeof(float), typeof(int));
            InvokeConvert(converter, source).Should().Be(expected);
        }

        [Theory]
        [InlineData(2.5, 2)]
        [InlineData(3.5, 4)]
        public void DoubleToLongRoundsMidpointsToEven(double source, long expected)
        {
            var converter = StaticConverters.GetConverter(typeof(double), typeof(long));
            InvokeConvert(converter, source).Should().Be(expected);
        }

        [Fact]
        public void DecimalToIntRoundsMidpointsToEven()
        {
            var converter = StaticConverters.GetConverter(typeof(decimal), typeof(int));
            InvokeConvert(converter, 2.5m).Should().Be(2);
            InvokeConvert(converter, 3.5m).Should().Be(4);
        }

        [Fact]
        public void DoubleToSByteRoundsMidpointsToEven()
        {
            var converter = StaticConverters.GetConverter(typeof(double), typeof(sbyte));
            InvokeConvert(converter, 2.5).Should().Be((sbyte)2);
            InvokeConvert(converter, 3.5).Should().Be((sbyte)4);
        }

        [Fact]
        public void OutOfRangeThrowsConversionException()
        {
            var toInt = StaticConverters.GetConverter(typeof(double), typeof(int));
            var ex = ((Action)(() => InvokeConvert(toInt, 3e9))).Should().Throw<ConversionException>().Which;
            ex.InnerException.Should().BeOfType<OverflowException>();

            var toByte = StaticConverters.GetConverter(typeof(int), typeof(byte));
            InvokeConvert(toByte, 200).Should().Be((byte)200);
            ((Action)(() => InvokeConvert(toByte, 300))).Should().Throw<ConversionException>();
            ((Action)(() => InvokeConvert(toByte, -1))).Should().Throw<ConversionException>();

            var toSByte = StaticConverters.GetConverter(typeof(int), typeof(sbyte));
            ((Action)(() => InvokeConvert(toSByte, 200))).Should().Throw<ConversionException>();

            var toUShort = StaticConverters.GetConverter(typeof(int), typeof(ushort));
            InvokeConvert(toUShort, 65535).Should().Be((ushort)65535);
            ((Action)(() => InvokeConvert(toUShort, 70000))).Should().Throw<ConversionException>();

            var toUInt = StaticConverters.GetConverter(typeof(long), typeof(uint));
            InvokeConvert(toUInt, 4294967295L).Should().Be(4294967295u);
            ((Action)(() => InvokeConvert(toUInt, -1L))).Should().Throw<ConversionException>();

            var toULong = StaticConverters.GetConverter(typeof(long), typeof(ulong));
            InvokeConvert(toULong, 9223372036854775807L).Should().Be(9223372036854775807ul);
            ((Action)(() => InvokeConvert(toULong, -1L))).Should().Throw<ConversionException>();
        }

        [Fact]
        public void MalformedStringThrowsConversionException()
        {
            var converter = StaticConverters.GetConverter(typeof(string), typeof(int));
            var ex = ((Action)(() => InvokeConvert(converter, "abc"))).Should().Throw<ConversionException>().Which;
            ex.InnerException.Should().BeOfType<FormatException>();

            var toByte = StaticConverters.GetConverter(typeof(string), typeof(byte));
            InvokeConvert(toByte, "200").Should().Be((byte)200);
            ((Action)(() => InvokeConvert(toByte, "300"))).Should().Throw<ConversionException>();
        }

        [Fact]
        public void StringParsingUsesInvariantCulture()
        {
            var original = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo("de-DE");
                var toDouble = StaticConverters.GetConverter(typeof(string), typeof(double));
                InvokeConvert(toDouble, "1.5").Should().Be(1.5);
                InvokeConvert(toDouble, "1234.5").Should().Be(1234.5);
                // de-DE would read "1.234,5" as 1234.5 — invariant parsing rejects it
                ((Action)(() => InvokeConvert(toDouble, "1.234,5"))).Should().Throw<ConversionException>();
                var toInt = StaticConverters.GetConverter(typeof(string), typeof(int));
                InvokeConvert(toInt, "42").Should().Be(42);
            }
            finally
            {
                CultureInfo.CurrentCulture = original;
            }
        }

        [Fact]
        public void BoolSourceConvertsToOneOrZero()
        {
            foreach (var type in new[] { typeof(sbyte), typeof(byte), typeof(short), typeof(ushort), typeof(int), typeof(uint), typeof(long), typeof(ulong), typeof(float), typeof(double), typeof(decimal) })
            {
                var converter = StaticConverters.GetConverter(typeof(bool), type);
                InvokeConvert(converter, true).Should().Be(Convert.ChangeType(1, type));
                InvokeConvert(converter, false).Should().Be(Convert.ChangeType(0, type));
            }
        }

        [Fact]
        public void DirectlyConstructedConverterHandlesBoolSource()
        {
            new ConvertToDouble<bool>().Convert(true).Should().Be(1.0);
            new ConvertToDouble<bool>().Convert(false).Should().Be(0.0);
            new ConvertToInt<bool>().Convert(true).Should().Be(1);
        }

        [Fact]
        public void CharSourceConvertsToIntegralTargets()
        {
            new ConvertToInt<char>().Convert('A').Should().Be(65);
            new ConvertToByte<char>().Convert('A').Should().Be((byte)65);
            new ConvertToLong<char>().Convert('A').Should().Be(65L);
        }

        [Fact]
        public void CharSourceToFloatTargetThrows()
        {
            // The base class library does not support char to floating-point conversion
            var converter = new ConvertToDouble<char>();
            ((Action)(() => converter.Convert('A'))).Should().Throw<ConversionException>();
        }

        [Fact]
        public void DateTimeSourceToNumericThrowsConversionException()
        {
            var converter = new ConvertToDouble<DateTime>();
            ((Action)(() => converter.Convert(new DateTime(2020, 1, 2)))).Should().Throw<ConversionException>();
            // The factory rejects DateTime sources outright
            ((Action)(() => StaticConverters.GetConverter(typeof(DateTime), typeof(double))))
                .Should().Throw<NotImplementedException>();
        }

        [Fact]
        public void CustomTypeWithRegisteredConverterIsUsed()
        {
            var converter = new ConvertToDouble<DoublingValue>();
            converter.Convert(new DoublingValue { Value = 21 }).Should().Be(42.0);
        }

        [Fact]
        public void CustomTypeWithoutConverterThrows()
        {
            var converter = new ConvertToDouble<PlainValue>();
            ((Action)(() => converter.Convert(new PlainValue { Value = 1 }))).Should().Throw<ConversionException>();
        }

        [Fact]
        public void EnumSourceConvertersWork()
        {
            var toInt = StaticConverters.GetConverter<DayOfWeek, int>();
            toInt.From.Should().Be(typeof(DayOfWeek));
            toInt.Convert(DayOfWeek.Friday).Should().Be(5);
            toInt.Convert(DayOfWeek.Sunday).Should().Be(0);

            var toDouble = StaticConverters.GetConverter<DayOfWeek, double>();
            toDouble.Convert(DayOfWeek.Friday).Should().Be(5.0);

            var toBool = StaticConverters.GetConverter<DayOfWeek, bool>();
            toBool.Convert(DayOfWeek.Friday).Should().BeTrue();
            toBool.Convert(DayOfWeek.Sunday).Should().BeFalse();

            var toByte = StaticConverters.GetConverter<TestByteEnum, byte>();
            toByte.Convert(TestByteEnum.Three).Should().Be((byte)3);
            toByte.Convert(TestByteEnum.Zero).Should().Be((byte)0);

            var toString = StaticConverters.GetConverter<DayOfWeek, string>();
            toString.Convert(DayOfWeek.Friday).Should().Be("Friday");
        }

        [Fact]
        public void EnumTargetConvertersWork()
        {
            var fromInt = StaticConverters.GetConverter<int, DayOfWeek>();
            fromInt.Convert(5).Should().Be(DayOfWeek.Friday);

            var fromString = StaticConverters.GetConverter<string, DayOfWeek>();
            fromString.Convert("5").Should().Be(DayOfWeek.Friday);
            ((Action)(() => fromString.Convert("Friday"))).Should().Throw<ConversionException>();

            var fromEnum = StaticConverters.GetConverter<DayOfWeek, TestIntEnum>();
            fromEnum.Convert(DayOfWeek.Friday).Should().Be(TestIntEnum.Five);

            // Unsupported source types still fail fast at the factory
            ((Action)(() => StaticConverters.GetConverter<DateTime, DayOfWeek>()))
                .Should().Throw<NotImplementedException>();
        }

        [Fact]
        public void StringTargetConverterWorks()
        {
            var converter = StaticConverters.GetConverter(typeof(int), typeof(string));
            converter.To.Should().Be(typeof(string));
            InvokeConvert(converter, 42).Should().Be("42");

            var fromBool = StaticConverters.GetConverter(typeof(bool), typeof(string));
            InvokeConvert(fromBool, true).Should().Be("True");

            var identity = StaticConverters.GetConverter(typeof(string), typeof(string));
            InvokeConvert(identity, "abc").Should().Be("abc");
        }

        [Theory]
        [InlineData(typeof(char))]
        [InlineData(typeof(DateTime))]
        [InlineData(typeof(Guid))]
        public void UnsupportedTargetsThrowNotImplementedException(Type target)
        {
            ((Action)(() => StaticConverters.GetConverter(typeof(int), target)))
                .Should().Throw<NotImplementedException>();
        }

        [Fact]
        public void UnsupportedSourcesThrowNotImplementedException()
        {
            ((Action)(() => StaticConverters.GetConverter(typeof(DateTime), typeof(int))))
                .Should().Throw<NotImplementedException>();
            ((Action)(() => StaticConverters.GetConverter(typeof(Guid), typeof(int))))
                .Should().Throw<NotImplementedException>();
        }

        [Fact]
        public void FactoryConvertersReportFromAndTo()
        {
            var converter = StaticConverters.GetConverter(typeof(int), typeof(double));
            converter.From.Should().Be(typeof(int));
            converter.To.Should().Be(typeof(double));
            InvokeConvert(converter, 42).Should().Be(42.0);

            var fromByte = StaticConverters.GetConverter(typeof(byte), typeof(double));
            InvokeConvert(fromByte, (byte)200).Should().Be(200.0);

            var generic = StaticConverters.GetConverter<int, byte>();
            generic.Convert(200).Should().Be((byte)200);
        }

        [Fact]
        public void NopConverterRoundTrips()
        {
            var converter = new NopConverter<int>();
            converter.From.Should().Be(typeof(int));
            converter.To.Should().Be(typeof(int));
            converter.Convert(5).Should().Be(5);
        }

        [Fact]
        public void CustomConversionFunctionAdaptsFunction()
        {
            var converter = new CustomConversionFunction<int, string>(x => x.ToString(CultureInfo.InvariantCulture));
            converter.From.Should().Be(typeof(int));
            converter.To.Should().Be(typeof(string));
            converter.Convert(5).Should().Be("5");

            var throwing = new CustomConversionFunction<int, string>(_ => throw new InvalidOperationException("boom"));
            ((Action)(() => throwing.Convert(1))).Should().Throw<InvalidOperationException>();
        }
    }
}