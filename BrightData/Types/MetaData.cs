using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;

namespace BrightData.Types
{
    /// <summary>
    /// Unstructured meta data store
    /// </summary>
    /// <remarks>
    /// Instances of this class are not thread safe - concurrent reads and writes must be
    /// synchronised externally.
    /// </remarks>
    public class MetaData
    {
        readonly Dictionary<string, IConvertible> _values = [];
        readonly List<string> _orderedValues = [];

        /// <summary>
        /// Constructor
        /// </summary>
        /// <param name="metaData">Existing meta data to copy from</param>
        /// <param name="keys">Keys to copy (or all if none specified)</param>
        public MetaData(MetaData? metaData = null, params string[] keys)
        {
            if (metaData != null)
            {
                if (keys.Length == 0)
                    keys = [.. metaData._orderedValues];

                foreach (var item in keys)
                {
                    if (metaData._values.TryGetValue(item, out var val))
                        _values[item] = val;
                }

                var keySet = new HashSet<string>(keys);
                _orderedValues.AddRange(metaData._orderedValues.Where(v => keySet.Contains(v)));
            }
        }

        /// <summary>
        /// Constructor
        /// </summary>
        /// <param name="metaData">Object with meta data to copy from</param>
        /// <param name="keys">Keys to copy (or all if none specified)</param>
        public MetaData(IHaveMetaData metaData, params string[] keys) : this(metaData.MetaData, keys) { }

        /// <summary>
        /// Creates metadata from a binary reader
        /// </summary>
        /// <param name="reader">Reader</param>
        public MetaData(BinaryReader reader)
        {
            ReadFrom(reader);
        }

        /// <summary>
        /// Copies this to another metadata store
        /// </summary>
        /// <param name="metadata">Other meta data store</param>
        /// <param name="keys">Keys to copy (optional)</param>
        public void CopyTo(MetaData metadata, params string[] keys)
        {
            if (keys.Length == 0)
                keys = [.. _orderedValues];

            foreach (var key in keys)
            {
                // the source is checked first - a key present in the target but absent from
                // this store is left untouched rather than throwing
                if (!_values.TryGetValue(key, out var value))
                    continue;

                if (metadata._values.ContainsKey(key))
                    metadata._values[key] = value;
                else
                {
                    metadata._orderedValues.Add(key);
                    metadata._values.Add(key, value);
                }
            }
        }

        /// <summary>
        /// Returns a value
        /// </summary>
        /// <param name="name">Name of the value</param>
        /// <returns></returns>
        public object? Get(string name)
        {
            return _values.GetValueOrDefault(name);
        }

        /// <summary>
        /// Returns a typed nullable value. Note that for value types, <c>T?</c> on an
        /// unconstrained type parameter is simply <c>T</c>, so a missing value returns
        /// <c>default(T)</c> rather than null - use <see cref="GetNullableValue{T}(string)"/>
        /// to get a true <see cref="System.Nullable{T}"/> result
        /// </summary>
        /// <remarks>
        /// The store is untyped: values are cast rather than converted, so a stored value
        /// whose type does not match <typeparamref name="T"/> throws
        /// <see cref="InvalidCastException"/>.
        /// </remarks>
        /// <param name="name">Name of the value</param>
        /// <typeparam name="T"></typeparam>
        /// <returns></returns>
        public T? GetNullable<T>(string name)
        {
            if (_values.TryGetValue(name, out var obj))
                return (T)obj;
            return default;
        }

        /// <summary>
        /// Returns a typed nullable value, or null if the value has not been set. The struct
        /// constraint ensures that value types receive a true <see cref="System.Nullable{T}"/>
        /// </summary>
        /// <remarks>
        /// The store is untyped: values are cast rather than converted, so a stored value
        /// whose type does not match <typeparamref name="T"/> throws
        /// <see cref="InvalidCastException"/>.
        /// </remarks>
        /// <param name="name">Name of the value</param>
        /// <typeparam name="T">Type of the value</typeparam>
        /// <returns></returns>
        public T? GetNullableValue<T>(string name) where T : struct
        {
            if (_values.TryGetValue(name, out var obj))
                return (T)obj;
            return null;
        }

        /// <summary>
        /// Returns a typed value
        /// </summary>
        /// <remarks>
        /// The store is untyped: values are cast rather than converted, so a stored value
        /// whose type does not match <typeparamref name="T"/> throws
        /// <see cref="InvalidCastException"/>.
        /// </remarks>
        /// <param name="name">Name of the value</param>
        /// <param name="valueIfMissing">Value to return if the value has not been set</param>
        /// <typeparam name="T"></typeparam>
        /// <returns></returns>
        public T Get<T>(string name, T valueIfMissing)
            where T : IConvertible
        {
            if (_values.TryGetValue(name, out var obj))
                return (T)obj;
            return valueIfMissing;
        }

        /// <summary>
        /// Returns an existing value, throwing <see cref="KeyNotFoundException"/> if not found
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="name">Name of the value</param>
        /// <returns></returns>
        /// <exception cref="KeyNotFoundException">The named value has not been set</exception>
        /// <remarks>
        /// The store is untyped: values are cast rather than converted, so a stored value
        /// whose type does not match <typeparamref name="T"/> throws
        /// <see cref="InvalidCastException"/>.
        /// </remarks>
        public T GetOrThrow<T>(string name) where T : IConvertible
        {
            if (_values.TryGetValue(name, out var obj))
                return (T)obj;
            throw new KeyNotFoundException($"Named value not found: {name}");
        }

        /// <summary>
        /// Sets a named value
        /// </summary>
        /// <param name="name">Name of the value</param>
        /// <param name="value">Value - setting null removes any existing value with that name</param>
        /// <typeparam name="T"></typeparam>
        /// <returns></returns>
        public T Set<T>(string name, T value) where T : IConvertible
        {
            Set(name, (IConvertible)value);
            return value;
        }

        /// <summary>
        /// XML representation of the metadata
        /// </summary>
        public string AsXml
        {
            get
            {
                var ret = new StringBuilder();
                using (var writer = XmlWriter.Create(new StringWriter(ret), new XmlWriterSettings
                {
                    // the target is a text writer, so an encoding setting has no effect here
                    OmitXmlDeclaration = true
                }))
                {
                    writer.WriteStartElement("metadata");
                    foreach (var (Name, Value, StringValue) in GetNonEmpty())
                    {
                        writer.WriteStartElement("item");
                        writer.WriteAttributeString("name", Name);
                        writer.WriteAttributeString("type", Value.GetTypeCode().ToType().ToString());
                        writer.WriteValue(StringValue);
                        writer.WriteEndElement();
                    }

                    writer.WriteEndElement();
                }

                return ret.ToString();
            }
        }

        void Set(string name, IConvertible value)
        {
            if (value is null)
            {
                // null cannot be serialised - treat it as a removal so that the store stays
                // consistent (GetNonEmpty/WriteTo/AsXml/ToString would otherwise fail on it)
                Remove(name);
                return;
            }

            if (!_values.ContainsKey(name))
                _orderedValues.Add(name);
            _values[name] = value;
        }

        /// <summary>
        /// Writes meta data
        /// </summary>
        /// <param name="writer"></param>
        public void WriteTo(BinaryWriter writer)
        {
            var items = GetNonEmpty().ToList();
            writer.Write(items.Count);
            foreach (var item in items)
            {
                writer.Write(item.Name);
                var typeCode = item.Value.GetTypeCode();
                writer.Write((byte)typeCode);
                writer.Write(item.StringValue);
            }
        }

        /// <summary>
        /// Reads values from a binary reader
        /// </summary>
        /// <param name="reader"></param>
        /// <exception cref="InvalidDataException">Thrown if a stored value cannot be converted back - eg the source is corrupt or was written by an incompatible version</exception>
        public void ReadFrom(BinaryReader reader)
        {
            var count = reader.ReadInt32();
            for (var i = 0; i < count; i++)
            {
                var name = reader.ReadString();
                var typeCode = (TypeCode)reader.ReadByte();
                var str = reader.ReadString();
                object? obj;
                try
                {
                    // WriteTo always emits invariant strings, so they must be parsed the same
                    // way regardless of the machine's current culture
                    obj = typeCode == TypeCode.DateTime
                        // round-trip format written by Write - parse with RoundtripKind so that
                        // the Utc/Local/Unspecified kind survives intact
                        ? DateTime.Parse(str, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)
                        : TypeDescriptor.GetConverter(typeCode.ToType()).ConvertFromString(null, CultureInfo.InvariantCulture, str);
                }
                catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidCastException or NotSupportedException or OverflowException)
                {
                    throw new InvalidDataException($"Metadata value '{name}' of type '{typeCode}' could not be read from '{str}'", ex);
                }

                if (obj is IConvertible convertible)
                    Set(name, convertible);
            }
        }

        /// <summary>
        /// Returns all value names with the specified prefix
        /// </summary>
        /// <param name="prefix">Prefix to query</param>
        /// <returns></returns>
        public IEnumerable<string> GetStringsWithPrefix(string prefix)
        {
            // iterate the ordered list so results arrive in insertion order deterministically
            return _orderedValues.Where(key => key.StartsWith(prefix, StringComparison.Ordinal));
        }

        static string Write(IConvertible value)
        {
            var typeCode = value.GetTypeCode();
            return typeCode switch
            {
                // all formats must be invariant so that ReadFrom can parse them the same way
                // regardless of the machine's current culture
                TypeCode.Double => ((double)value).ToString("G17", CultureInfo.InvariantCulture),
                TypeCode.Single => ((float)value).ToString("G9", CultureInfo.InvariantCulture),
                TypeCode.DateTime => ((DateTime)value).ToString("o", CultureInfo.InvariantCulture),
                _ => value.ToString(CultureInfo.InvariantCulture)
            };
        }

        /// <summary>
        /// Returns non empty metadata
        /// </summary>
        /// <remarks>
        /// Enum values are normalised to their underlying numeric type: a boxed enum reports
        /// the <see cref="TypeCode"/> of its underlying type but <c>ToString()</c> yields the
        /// enum name, which would not parse back - normalising keeps the type code, the string
        /// form and the XML type attribute consistent.
        /// </remarks>
        /// <returns></returns>
        public IEnumerable<(string Name, IConvertible Value, string StringValue)> GetNonEmpty()
        {
            foreach (var name in _orderedValues)
            {
                if (!_values.TryGetValue(name, out var val))
                    continue;

                if (val is Enum enumValue)
                    val = (IConvertible)Convert.ChangeType(enumValue, Enum.GetUnderlyingType(enumValue.GetType()), CultureInfo.InvariantCulture);

                var str = Write(val);
                if (!string.IsNullOrWhiteSpace(str))
                    yield return (name, val, str);
            }
        }

        /// <inheritdoc />
        public override string ToString()
        {
            return string.Join(", ", _orderedValues.Select(v => v + ": " + _values[v].ToString(CultureInfo.InvariantCulture)));
        }

        /// <summary>
        /// Checks if a value has been set
        /// </summary>
        /// <param name="key">Name of the value</param>
        /// <returns></returns>
        public bool Has(string key) => _values.ContainsKey(key);

        /// <summary>
        /// Removes a value
        /// </summary>
        /// <param name="key">Name of the value</param>
        public void Remove(string key)
        {
            if (_values.Remove(key))
                _orderedValues.Remove(key);
        }

        /// <summary>
        /// Returns all keys that have been set
        /// </summary>
        /// <remarks>
        /// The returned sequence is a read-only view and cannot be used to mutate the
        /// underlying key list.
        /// </remarks>
        public IEnumerable<string> AllKeys => _orderedValues.AsReadOnly();

        /// <summary>
        /// Creates a clone of the current metadata
        /// </summary>
        public MetaData Clone()
        {
            var ret = new MetaData();
            CopyTo(ret);
            return ret;
        }
    }
}
