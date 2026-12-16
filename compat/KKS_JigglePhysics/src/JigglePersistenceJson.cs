using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;

namespace KksJigglePhysics
{
    internal static class JigglePersistenceJson
    {
        public static string Serialize(object value)
        {
            StringBuilder builder = new StringBuilder(8192);
            WriteValue(builder, value);
            return builder.ToString();
        }

        public static T Deserialize<T>(string json) where T : new()
        {
            object root = new Reader(json).ReadDocument();
            Dictionary<string, object> map = root as Dictionary<string, object>;
            if (map == null)
                throw new FormatException("JSON root must be an object.");
            T result = new T();
            PopulateObject(result, map);
            return result;
        }

        private static void WriteValue(StringBuilder builder, object value)
        {
            if (value == null)
            {
                builder.Append("null");
                return;
            }
            string text = value as string;
            if (text != null)
            {
                WriteString(builder, text);
                return;
            }
            Type type = value.GetType();
            if (type == typeof(bool))
            {
                builder.Append((bool)value ? "true" : "false");
                return;
            }
            if (type.IsEnum)
            {
                builder.Append(Convert.ToInt32(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture));
                return;
            }
            if (type == typeof(float))
            {
                float number = (float)value;
                if (float.IsNaN(number) || float.IsInfinity(number))
                    throw new FormatException("Cannot serialize a non-finite float value.");
                builder.Append(number.ToString("R", CultureInfo.InvariantCulture));
                return;
            }
            if (type == typeof(double))
            {
                double number = (double)value;
                if (double.IsNaN(number) || double.IsInfinity(number))
                    throw new FormatException("Cannot serialize a non-finite double value.");
                builder.Append(number.ToString("R", CultureInfo.InvariantCulture));
                return;
            }
            if (type.IsPrimitive || type == typeof(decimal))
            {
                builder.Append(Convert.ToString(value, CultureInfo.InvariantCulture));
                return;
            }
            IEnumerable enumerable = value as IEnumerable;
            if (enumerable != null)
            {
                builder.Append('[');
                bool first = true;
                foreach (object item in enumerable)
                {
                    if (!first)
                        builder.Append(',');
                    first = false;
                    WriteValue(builder, item);
                }
                builder.Append(']');
                return;
            }

            builder.Append('{');
            FieldInfo[] fields = type.GetFields(BindingFlags.Instance | BindingFlags.Public);
            for (int i = 0; i < fields.Length; i++)
            {
                if (i > 0)
                    builder.Append(',');
                WriteString(builder, fields[i].Name);
                builder.Append(':');
                WriteValue(builder, fields[i].GetValue(value));
            }
            builder.Append('}');
        }

        private static void WriteString(StringBuilder builder, string value)
        {
            builder.Append('"');
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                switch (c)
                {
                    case '"': builder.Append("\\\""); break;
                    case '\\': builder.Append("\\\\"); break;
                    case '\b': builder.Append("\\b"); break;
                    case '\f': builder.Append("\\f"); break;
                    case '\n': builder.Append("\\n"); break;
                    case '\r': builder.Append("\\r"); break;
                    case '\t': builder.Append("\\t"); break;
                    default:
                        if (c < 32)
                            builder.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else
                            builder.Append(c);
                        break;
                }
            }
            builder.Append('"');
        }

        private static void PopulateObject(object target, Dictionary<string, object> map)
        {
            FieldInfo[] fields = target.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public);
            for (int i = 0; i < fields.Length; i++)
            {
                object raw;
                FieldInfo field = fields[i];
                if (!map.TryGetValue(field.Name, out raw))
                    continue;
                object converted = ConvertTo(raw, field.FieldType, field.GetValue(target));
                if (converted != null || !field.FieldType.IsValueType)
                    field.SetValue(target, converted);
            }
        }

        private static object ConvertTo(object value, Type targetType, object existing)
        {
            if (value == null)
                return targetType.IsValueType ? existing : null;
            if (targetType == typeof(string))
                return value as string ?? Convert.ToString(value, CultureInfo.InvariantCulture);
            if (targetType == typeof(bool))
                return Convert.ToBoolean(value, CultureInfo.InvariantCulture);
            if (targetType == typeof(int))
                return Convert.ToInt32(value, CultureInfo.InvariantCulture);
            if (targetType == typeof(long))
                return Convert.ToInt64(value, CultureInfo.InvariantCulture);
            if (targetType == typeof(float))
                return Convert.ToSingle(value, CultureInfo.InvariantCulture);
            if (targetType == typeof(double))
                return Convert.ToDouble(value, CultureInfo.InvariantCulture);
            if (targetType.IsEnum)
            {
                double enumNumber = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                if (enumNumber != Math.Truncate(enumNumber)
                    || enumNumber < int.MinValue || enumNumber > int.MaxValue)
                    throw new FormatException("Enum values must be integers.");
                return Enum.ToObject(targetType, (int)enumNumber);
            }
            if (targetType.IsArray)
            {
                List<object> values = value as List<object>;
                if (values == null)
                    return existing;
                Type itemType = targetType.GetElementType();
                Array result = Array.CreateInstance(itemType, values.Count);
                for (int i = 0; i < values.Count; i++)
                    result.SetValue(ConvertTo(values[i], itemType, null), i);
                return result;
            }
            if (typeof(IList).IsAssignableFrom(targetType) && targetType.IsGenericType)
            {
                List<object> values = value as List<object>;
                IList list = existing as IList ?? (IList)Activator.CreateInstance(targetType);
                list.Clear();
                if (values == null)
                    return list;
                Type itemType = targetType.GetGenericArguments()[0];
                for (int i = 0; i < values.Count; i++)
                    list.Add(ConvertTo(values[i], itemType, null));
                return list;
            }
            Dictionary<string, object> map = value as Dictionary<string, object>;
            if (map == null)
                return existing;
            object target = existing ?? Activator.CreateInstance(targetType, true);
            PopulateObject(target, map);
            return target;
        }

        private sealed class Reader
        {
            private readonly string _text;
            private int _position;

            public Reader(string text)
            {
                _text = text ?? string.Empty;
            }

            public object ReadDocument()
            {
                SkipWhiteSpace();
                object value = ReadValue();
                SkipWhiteSpace();
                if (_position != _text.Length)
                    throw Error("Unexpected trailing content.");
                return value;
            }

            private object ReadValue()
            {
                SkipWhiteSpace();
                if (_position >= _text.Length)
                    throw Error("Unexpected end of JSON.");
                char c = _text[_position];
                if (c == '{') return ReadObject();
                if (c == '[') return ReadArray();
                if (c == '"') return ReadString();
                if (c == 't') { ReadLiteral("true"); return true; }
                if (c == 'f') { ReadLiteral("false"); return false; }
                if (c == 'n') { ReadLiteral("null"); return null; }
                if (c == '-' || c >= '0' && c <= '9') return ReadNumber();
                throw Error("Unexpected token.");
            }

            private Dictionary<string, object> ReadObject()
            {
                Dictionary<string, object> result = new Dictionary<string, object>(StringComparer.Ordinal);
                _position++;
                SkipWhiteSpace();
                if (Consume('}')) return result;
                while (true)
                {
                    SkipWhiteSpace();
                    if (_position >= _text.Length || _text[_position] != '"')
                        throw Error("Object property name must be a string.");
                    string key = ReadString();
                    SkipWhiteSpace();
                    Require(':');
                    result[key] = ReadValue();
                    SkipWhiteSpace();
                    if (Consume('}')) return result;
                    Require(',');
                }
            }

            private List<object> ReadArray()
            {
                List<object> result = new List<object>();
                _position++;
                SkipWhiteSpace();
                if (Consume(']')) return result;
                while (true)
                {
                    result.Add(ReadValue());
                    SkipWhiteSpace();
                    if (Consume(']')) return result;
                    Require(',');
                }
            }

            private string ReadString()
            {
                Require('"');
                StringBuilder builder = new StringBuilder();
                while (_position < _text.Length)
                {
                    char c = _text[_position++];
                    if (c == '"') return builder.ToString();
                    if (c != '\\')
                    {
                        if (c < 32) throw Error("Control character in string.");
                        builder.Append(c);
                        continue;
                    }
                    if (_position >= _text.Length) throw Error("Incomplete string escape.");
                    char escaped = _text[_position++];
                    switch (escaped)
                    {
                        case '"': builder.Append('"'); break;
                        case '\\': builder.Append('\\'); break;
                        case '/': builder.Append('/'); break;
                        case 'b': builder.Append('\b'); break;
                        case 'f': builder.Append('\f'); break;
                        case 'n': builder.Append('\n'); break;
                        case 'r': builder.Append('\r'); break;
                        case 't': builder.Append('\t'); break;
                        case 'u': builder.Append(ReadUnicode()); break;
                        default: throw Error("Invalid string escape.");
                    }
                }
                throw Error("Unterminated string.");
            }

            private char ReadUnicode()
            {
                if (_position + 4 > _text.Length) throw Error("Incomplete unicode escape.");
                int code;
                if (!int.TryParse(_text.Substring(_position, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code))
                    throw Error("Invalid unicode escape.");
                _position += 4;
                return (char)code;
            }

            private object ReadNumber()
            {
                int start = _position;
                if (_text[_position] == '-') _position++;
                ReadDigits();
                bool floating = false;
                if (_position < _text.Length && _text[_position] == '.')
                {
                    floating = true;
                    _position++;
                    ReadDigits();
                }
                if (_position < _text.Length && (_text[_position] == 'e' || _text[_position] == 'E'))
                {
                    floating = true;
                    _position++;
                    if (_position < _text.Length && (_text[_position] == '+' || _text[_position] == '-')) _position++;
                    ReadDigits();
                }
                string token = _text.Substring(start, _position - start);
                if (floating)
                {
                    double real;
                    if (!double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out real))
                        throw Error("Invalid number.");
                    if (double.IsNaN(real) || double.IsInfinity(real))
                        throw Error("Number is outside the supported finite range.");
                    return real;
                }
                long integer;
                if (!long.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out integer))
                    throw Error("Invalid integer.");
                return integer;
            }

            private void ReadDigits()
            {
                int start = _position;
                while (_position < _text.Length && _text[_position] >= '0' && _text[_position] <= '9') _position++;
                if (_position == start) throw Error("Expected a digit.");
            }

            private void ReadLiteral(string value)
            {
                if (_position + value.Length > _text.Length
                    || string.CompareOrdinal(_text, _position, value, 0, value.Length) != 0)
                    throw Error("Invalid literal.");
                _position += value.Length;
            }

            private bool Consume(char value)
            {
                if (_position >= _text.Length || _text[_position] != value) return false;
                _position++;
                return true;
            }

            private void Require(char value)
            {
                if (!Consume(value)) throw Error("Expected '" + value + "'.");
            }

            private void SkipWhiteSpace()
            {
                while (_position < _text.Length && char.IsWhiteSpace(_text[_position])) _position++;
            }

            private FormatException Error(string message)
            {
                return new FormatException(message + " Position " + _position + ".");
            }
        }
    }
}
