using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;

namespace Bridge.IstaManualAuth
{
    internal sealed class JsonFormatException : FormatException
    {
        internal JsonFormatException(string message) : base(message) { }
    }

    internal enum JsonKind
    {
        Null,
        Boolean,
        Integer,
        Double,
        String,
        Array,
        Object
    }

    internal abstract class JsonNode
    {
        internal abstract JsonKind Kind { get; }
        internal virtual string AsString() { return null; }
        internal virtual long? AsInt64() { return null; }
        internal virtual bool? AsBoolean() { return null; }
        internal abstract JsonNode DeepClone();
    }

    internal sealed class JsonValue : JsonNode
    {
        internal static readonly JsonValue Null = new JsonValue(JsonKind.Null, null);
        internal static readonly JsonValue True = new JsonValue(JsonKind.Boolean, true);
        internal static readonly JsonValue False = new JsonValue(JsonKind.Boolean, false);

        private readonly JsonKind kind;
        private readonly object raw;

        private JsonValue(JsonKind kind, object raw)
        {
            this.kind = kind;
            this.raw = raw;
        }

        internal static JsonValue FromString(string value)
        {
            return value == null ? Null : new JsonValue(JsonKind.String, value);
        }

        internal static JsonValue FromInt64(long value)
        {
            return new JsonValue(JsonKind.Integer, value);
        }

        internal static JsonValue FromDouble(double value)
        {
            return new JsonValue(JsonKind.Double, value);
        }

        internal static JsonValue FromBoolean(bool value)
        {
            return value ? True : False;
        }

        internal override JsonKind Kind { get { return kind; } }
        internal object RawValue { get { return raw; } }

        internal override string AsString()
        {
            return kind == JsonKind.String ? (string)raw : null;
        }

        internal override long? AsInt64()
        {
            return kind == JsonKind.Integer ? (long?)raw : null;
        }

        internal override bool? AsBoolean()
        {
            return kind == JsonKind.Boolean ? (bool?)raw : null;
        }

        internal override JsonNode DeepClone()
        {
            return this;
        }
    }

    internal sealed class JsonArray : JsonNode, IEnumerable<JsonNode>
    {
        private readonly List<JsonNode> items = new List<JsonNode>();

        internal override JsonKind Kind { get { return JsonKind.Array; } }
        internal int Count { get { return items.Count; } }

        internal JsonNode this[int index]
        {
            get { return items[index]; }
            set { items[index] = value ?? JsonValue.Null; }
        }

        internal void Add(JsonNode node)
        {
            items.Add(node ?? JsonValue.Null);
        }

        public IEnumerator<JsonNode> GetEnumerator() { return items.GetEnumerator(); }
        IEnumerator IEnumerable.GetEnumerator() { return items.GetEnumerator(); }

        internal override JsonNode DeepClone()
        {
            JsonArray copy = new JsonArray();
            for (int i = 0; i < items.Count; i++) copy.Add(items[i].DeepClone());
            return copy;
        }
    }

    internal sealed class JsonPropertyEntry
    {
        internal readonly string Name;
        internal JsonNode Value;
        internal JsonPropertyEntry(string name, JsonNode value) { Name = name; Value = value; }
    }

    internal sealed class JsonObject : JsonNode
    {
        private readonly Dictionary<string, JsonNode> map = new Dictionary<string, JsonNode>(StringComparer.Ordinal);
        private readonly List<JsonPropertyEntry> ordered = new List<JsonPropertyEntry>();

        internal override JsonKind Kind { get { return JsonKind.Object; } }
        internal int Count { get { return ordered.Count; } }

        internal JsonNode this[string key]
        {
            get
            {
                JsonNode node;
                return key != null && map.TryGetValue(key, out node) ? node : null;
            }
            set
            {
                if (key == null) throw new ArgumentNullException("key");
                JsonNode normalized = value ?? JsonValue.Null;
                if (map.ContainsKey(key)) {
                    map[key] = normalized;
                    for (int i = 0; i < ordered.Count; i++) {
                        if (String.Equals(ordered[i].Name, key, StringComparison.Ordinal)) {
                            ordered[i].Value = normalized;
                            break;
                        }
                    }
                } else {
                    map.Add(key, normalized);
                    ordered.Add(new JsonPropertyEntry(key, normalized));
                }
            }
        }

        internal bool ContainsKey(string key)
        {
            return key != null && map.ContainsKey(key);
        }

        internal IList<JsonPropertyEntry> Properties()
        {
            return ordered;
        }

        internal void Add(string key, JsonNode value)
        {
            if (key == null) throw new ArgumentNullException("key");
            if (map.ContainsKey(key)) throw new JsonFormatException("Duplicate property name: " + key);
            JsonNode normalized = value ?? JsonValue.Null;
            map.Add(key, normalized);
            ordered.Add(new JsonPropertyEntry(key, normalized));
        }

        internal void Remove(string key)
        {
            if (key == null || !map.Remove(key)) return;
            for (int i = 0; i < ordered.Count; i++) {
                if (String.Equals(ordered[i].Name, key, StringComparison.Ordinal)) {
                    ordered.RemoveAt(i);
                    break;
                }
            }
        }

        internal override JsonNode DeepClone()
        {
            JsonObject copy = new JsonObject();
            for (int i = 0; i < ordered.Count; i++) copy.Add(ordered[i].Name, ordered[i].Value.DeepClone());
            return copy;
        }

        internal string ToCompactString() { return StrictJson.Serialize(this, false); }
        internal string ToIndentedString() { return StrictJson.Serialize(this, true); }
    }

    internal static class StrictJson
    {
        private const int MaxDepth = 64;

        internal static JsonObject ParseObject(string text)
        {
            if (text == null) throw new JsonFormatException("Empty JSON.");
            string trimmed = text.TrimStart('\ufeff');
            int index = 0;
            SkipWhitespace(trimmed, ref index);
            if (index >= trimmed.Length || trimmed[index] != '{')
                throw new JsonFormatException("Expected JSON object.");
            JsonObject result = ReadObject(trimmed, ref index, 0);
            SkipWhitespace(trimmed, ref index);
            if (index != trimmed.Length)
                throw new JsonFormatException("Trailing content after JSON object.");
            return result;
        }

        internal static string Serialize(JsonNode node, bool indented)
        {
            StringBuilder sb = new StringBuilder();
            WriteNode(sb, node ?? JsonValue.Null, indented, 0);
            return sb.ToString();
        }

        internal static string SerializeIndented(object value)
        {
            if (value == null) return "null";
            JsonNode node = value as JsonNode;
            if (node != null) return Serialize(node, true);
            StringBuilder sb = new StringBuilder();
            WriteClrObject(sb, value, 0);
            return sb.ToString();
        }

        private static void WriteClrObject(StringBuilder sb, object value, int depth)
        {
            if (depth > MaxDepth) throw new JsonFormatException("Object serialization depth exceeded.");
            if (value == null) { sb.Append("null"); return; }
            JsonNode node = value as JsonNode;
            if (node != null) { WriteNode(sb, node, true, depth); return; }
            if (value is string) { WriteString(sb, (string)value); return; }
            if (value is bool) { sb.Append((bool)value ? "true" : "false"); return; }
            if (value is int || value is long || value is short || value is byte || value is sbyte || value is uint || value is ushort || value is ulong) {
                sb.Append(Convert.ToString(value, CultureInfo.InvariantCulture));
                return;
            }
            if (value is double || value is float || value is decimal) {
                sb.Append(Convert.ToString(value, CultureInfo.InvariantCulture));
                return;
            }
            IEnumerable enumerable = value as IEnumerable;
            if (enumerable != null) {
                List<object> items = new List<object>();
                foreach (object item in enumerable) items.Add(item);
                if (items.Count == 0) { sb.Append("[]"); return; }
                sb.Append('[');
                for (int i = 0; i < items.Count; i++) {
                    if (i > 0) sb.Append(',');
                    sb.Append("\r\n");
                    Indent(sb, depth + 1);
                    WriteClrObject(sb, items[i], depth + 1);
                }
                sb.Append("\r\n");
                Indent(sb, depth);
                sb.Append(']');
                return;
            }
            Type type = value.GetType();
            PropertyInfo[] props = type.GetProperties(BindingFlags.Instance | BindingFlags.Public);
            List<KeyValuePair<string, object>> entries = new List<KeyValuePair<string, object>>();
            for (int i = 0; i < props.Length; i++) {
                PropertyInfo prop = props[i];
                if (!prop.CanRead || prop.GetIndexParameters().Length != 0) continue;
                if (HasCustomAttribute(prop, "JsonIgnoreAttribute")) continue;
                string name = GetJsonPropertyName(prop) ?? prop.Name;
                entries.Add(new KeyValuePair<string, object>(name, prop.GetValue(value, null)));
            }
            if (entries.Count == 0) { sb.Append("{}"); return; }
            sb.Append('{');
            for (int i = 0; i < entries.Count; i++) {
                if (i > 0) sb.Append(',');
                sb.Append("\r\n");
                Indent(sb, depth + 1);
                WriteString(sb, entries[i].Key);
                sb.Append(": ");
                WriteClrObject(sb, entries[i].Value, depth + 1);
            }
            sb.Append("\r\n");
            Indent(sb, depth);
            sb.Append('}');
        }

        private static bool HasCustomAttribute(PropertyInfo prop, string attributeName)
        {
            object[] attrs = prop.GetCustomAttributes(true);
            for (int i = 0; i < attrs.Length; i++) {
                if (attrs[i].GetType().Name == attributeName) return true;
            }
            return false;
        }

        private static string GetJsonPropertyName(PropertyInfo prop)
        {
            object[] attrs = prop.GetCustomAttributes(true);
            for (int i = 0; i < attrs.Length; i++) {
                Type attrType = attrs[i].GetType();
                if (attrType.Name == "JsonPropertyAttribute") {
                    PropertyInfo nameProp = attrType.GetProperty("PropertyName", BindingFlags.Instance | BindingFlags.Public);
                    if (nameProp != null) {
                        string value = nameProp.GetValue(attrs[i], null) as string;
                        if (!String.IsNullOrEmpty(value)) return value;
                    }
                }
            }
            return null;
        }

        private static void WriteNode(StringBuilder sb, JsonNode node, bool indented, int depth)
        {
            switch (node.Kind) {
                case JsonKind.Null:
                    sb.Append("null");
                    return;
                case JsonKind.Boolean:
                    sb.Append(node.AsBoolean() == true ? "true" : "false");
                    return;
                case JsonKind.Integer:
                    sb.Append(((long)((JsonValue)node).RawValue).ToString(CultureInfo.InvariantCulture));
                    return;
                case JsonKind.Double:
                    sb.Append(((double)((JsonValue)node).RawValue).ToString("R", CultureInfo.InvariantCulture));
                    return;
                case JsonKind.String:
                    WriteString(sb, node.AsString());
                    return;
                case JsonKind.Array:
                    JsonArray arr = (JsonArray)node;
                    if (arr.Count == 0) { sb.Append("[]"); return; }
                    sb.Append('[');
                    for (int i = 0; i < arr.Count; i++) {
                        if (i > 0) sb.Append(',');
                        if (indented) { sb.Append("\r\n"); Indent(sb, depth + 1); }
                        WriteNode(sb, arr[i], indented, depth + 1);
                    }
                    if (indented) { sb.Append("\r\n"); Indent(sb, depth); }
                    sb.Append(']');
                    return;
                case JsonKind.Object:
                    JsonObject obj = (JsonObject)node;
                    IList<JsonPropertyEntry> props = obj.Properties();
                    if (props.Count == 0) { sb.Append("{}"); return; }
                    sb.Append('{');
                    for (int i = 0; i < props.Count; i++) {
                        if (i > 0) sb.Append(',');
                        if (indented) { sb.Append("\r\n"); Indent(sb, depth + 1); }
                        WriteString(sb, props[i].Name);
                        sb.Append(indented ? ": " : ":");
                        WriteNode(sb, props[i].Value, indented, depth + 1);
                    }
                    if (indented) { sb.Append("\r\n"); Indent(sb, depth); }
                    sb.Append('}');
                    return;
            }
        }

        private static void Indent(StringBuilder sb, int depth)
        {
            for (int i = 0; i < depth; i++) sb.Append("  ");
        }

        private static void WriteString(StringBuilder sb, string value)
        {
            sb.Append('"');
            for (int i = 0; i < value.Length; i++) {
                char c = value[i];
                switch (c) {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < ' ') {
                            sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        } else {
                            sb.Append(c);
                        }
                        break;
                }
            }
            sb.Append('"');
        }

        private static void SkipWhitespace(string s, ref int index)
        {
            while (index < s.Length) {
                char c = s[index];
                if (c == ' ' || c == '\t' || c == '\r' || c == '\n') index++;
                else break;
            }
        }

        private static JsonNode ReadValue(string s, ref int index, int depth)
        {
            if (depth > MaxDepth) throw new JsonFormatException("JSON nesting exceeds maximum depth.");
            SkipWhitespace(s, ref index);
            if (index >= s.Length) throw new JsonFormatException("Unexpected end of JSON.");
            char c = s[index];
            if (c == '{') return ReadObject(s, ref index, depth + 1);
            if (c == '[') return ReadArray(s, ref index, depth + 1);
            if (c == '"') return JsonValue.FromString(ReadString(s, ref index));
            if (c == 't') { ExpectLiteral(s, ref index, "true"); return JsonValue.True; }
            if (c == 'f') { ExpectLiteral(s, ref index, "false"); return JsonValue.False; }
            if (c == 'n') { ExpectLiteral(s, ref index, "null"); return JsonValue.Null; }
            if (c == '-' || (c >= '0' && c <= '9')) return ReadNumber(s, ref index);
            throw new JsonFormatException("Unexpected token in JSON.");
        }

        private static JsonObject ReadObject(string s, ref int index, int depth)
        {
            if (depth > MaxDepth) throw new JsonFormatException("JSON nesting exceeds maximum depth.");
            index++; // '{'
            JsonObject obj = new JsonObject();
            SkipWhitespace(s, ref index);
            if (index < s.Length && s[index] == '}') { index++; return obj; }
            while (true) {
                SkipWhitespace(s, ref index);
                if (index >= s.Length || s[index] != '"') throw new JsonFormatException("Expected property name.");
                string key = ReadString(s, ref index);
                SkipWhitespace(s, ref index);
                if (index >= s.Length || s[index] != ':') throw new JsonFormatException("Expected ':' after property name.");
                index++;
                JsonNode val = ReadValue(s, ref index, depth);
                obj.Add(key, val);
                SkipWhitespace(s, ref index);
                if (index >= s.Length) throw new JsonFormatException("Unterminated JSON object.");
                if (s[index] == '}') { index++; return obj; }
                if (s[index] != ',') throw new JsonFormatException("Expected ',' or '}' in JSON object.");
                index++;
            }
        }

        private static JsonArray ReadArray(string s, ref int index, int depth)
        {
            if (depth > MaxDepth) throw new JsonFormatException("JSON nesting exceeds maximum depth.");
            index++; // '['
            JsonArray arr = new JsonArray();
            SkipWhitespace(s, ref index);
            if (index < s.Length && s[index] == ']') { index++; return arr; }
            while (true) {
                arr.Add(ReadValue(s, ref index, depth));
                SkipWhitespace(s, ref index);
                if (index >= s.Length) throw new JsonFormatException("Unterminated JSON array.");
                if (s[index] == ']') { index++; return arr; }
                if (s[index] != ',') throw new JsonFormatException("Expected ',' or ']' in JSON array.");
                index++;
            }
        }

        private static string ReadString(string s, ref int index)
        {
            index++; // '"'
            StringBuilder sb = new StringBuilder();
            while (index < s.Length) {
                char c = s[index++];
                if (c == '"') return sb.ToString();
                if (c < ' ') throw new JsonFormatException("Unescaped control character in JSON string.");
                if (c == '\\') {
                    if (index >= s.Length) throw new JsonFormatException("Unterminated escape sequence.");
                    char esc = s[index++];
                    switch (esc) {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (index + 4 > s.Length) throw new JsonFormatException("Incomplete unicode escape.");
                            int code;
                            if (!Int32.TryParse(s.Substring(index, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out code))
                                throw new JsonFormatException("Invalid unicode escape.");
                            index += 4;
                            sb.Append((char)code);
                            break;
                        default:
                            throw new JsonFormatException("Invalid escape character.");
                    }
                } else {
                    sb.Append(c);
                }
            }
            throw new JsonFormatException("Unterminated JSON string.");
        }

        private static void ExpectLiteral(string s, ref int index, string literal)
        {
            if (index + literal.Length > s.Length ||
                String.CompareOrdinal(s, index, literal, 0, literal.Length) != 0)
                throw new JsonFormatException("Invalid JSON literal.");
            index += literal.Length;
        }

        private static JsonNode ReadNumber(string s, ref int index)
        {
            int start = index;
            if (s[index] == '-') index++;
            if (index >= s.Length) throw new JsonFormatException("Invalid JSON number.");
            if (s[index] == '0') {
                index++;
                if (index < s.Length && s[index] >= '0' && s[index] <= '9')
                    throw new JsonFormatException("Leading zeros are not allowed in JSON numbers.");
            } else if (s[index] >= '1' && s[index] <= '9') {
                while (index < s.Length && s[index] >= '0' && s[index] <= '9') index++;
            } else {
                throw new JsonFormatException("Invalid JSON number.");
            }
            bool isFloat = false;
            if (index < s.Length && s[index] == '.') {
                isFloat = true;
                index++;
                if (index >= s.Length || s[index] < '0' || s[index] > '9')
                    throw new JsonFormatException("Invalid JSON fraction.");
                while (index < s.Length && s[index] >= '0' && s[index] <= '9') index++;
            }
            if (index < s.Length && (s[index] == 'e' || s[index] == 'E')) {
                isFloat = true;
                index++;
                if (index < s.Length && (s[index] == '+' || s[index] == '-')) index++;
                if (index >= s.Length || s[index] < '0' || s[index] > '9')
                    throw new JsonFormatException("Invalid JSON exponent.");
                while (index < s.Length && s[index] >= '0' && s[index] <= '9') index++;
            }
            string raw = s.Substring(start, index - start);
            if (!isFloat) {
                long integer;
                if (Int64.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out integer))
                    return JsonValue.FromInt64(integer);
            }
            double dbl;
            if (!Double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out dbl) ||
                Double.IsNaN(dbl) || Double.IsInfinity(dbl))
                throw new JsonFormatException("JSON number out of range.");
            return JsonValue.FromDouble(dbl);
        }
    }
}
