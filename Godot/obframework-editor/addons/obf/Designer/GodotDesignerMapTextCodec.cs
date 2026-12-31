#if TOOLS
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using ObFramework.Editor.Core;

namespace ObFramework.GodotEditor.Designer
{
    /// <summary>Lossless line-oriented text codec for Designer enum Map editing and smoke testing.</summary>
    internal static class GodotDesignerMapTextCodec
    {
        public static string Format(List<GodotDesignerMapEntry>? map)
        {
            if (map == null || map.Count == 0) return string.Empty;
            return string.Join("\n", map.Select(item =>
            {
                var key = item.Key == null || item.Key.Kind == GodotDesignerConstantKind.Null
                    ? "null"
                    : $"{item.Key.EnumType}.{item.Key.Value}";
                var val = item.Value.Kind switch
                {
                    GodotDesignerConstantKind.Null => "null",
                    GodotDesignerConstantKind.Bool => item.Value.Value,
                    GodotDesignerConstantKind.Int => item.Value.Value,
                    GodotDesignerConstantKind.Long => item.Value.Value + "L",
                    GodotDesignerConstantKind.Float => item.Value.Value + "f",
                    GodotDesignerConstantKind.Double => item.Value.Value + "d",
                    GodotDesignerConstantKind.Char => item.Value.TryFormatLiteral(out var chLit, out _) ? chLit : "'" + item.Value.Value + "'",
                    GodotDesignerConstantKind.String => EditorNaming.ToCSharpStringLiteral(item.Value.Value),
                    GodotDesignerConstantKind.Enum => $"enum({item.Value.EnumType}.{item.Value.Value})",
                    GodotDesignerConstantKind.Type => $"typeof({item.Value.Value})",
                    _ => item.Value.Value,
                };
                return $"{key} = {val}";
            }));
        }

        public static List<GodotDesignerMapEntry>? Parse(string text, out string? error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(text)) return null;
            var list = new List<GodotDesignerMapEntry>();
            foreach (var rawLine in text.Split('\n'))
            {
                var line = rawLine.Trim();
                if (line.Length == 0) continue;
                var eq = line.IndexOf('=');
                if (eq <= 0)
                {
                    error = $"枚举 Map 格式无效：'{line}'（期望 EnumType.Member = 显示值）。";
                    return null;
                }
                var keyText = line.Substring(0, eq).Trim();
                var valText = line.Substring(eq + 1).Trim();
                GodotDesignerConstant key;
                if (string.Equals(keyText, "null", StringComparison.OrdinalIgnoreCase))
                {
                    key = new GodotDesignerConstant { Kind = GodotDesignerConstantKind.Null };
                }
                else
                {
                    var dot = keyText.LastIndexOf('.');
                    if (dot <= 0 || dot == keyText.Length - 1)
                    {
                        error = $"枚举 Map 键无效：'{keyText}'（期望 EnumType.Member 或 null）。";
                        return null;
                    }
                    key = new GodotDesignerConstant
                    {
                        Kind = GodotDesignerConstantKind.Enum,
                        EnumType = keyText.Substring(0, dot).Trim(),
                        Value = keyText.Substring(dot + 1).Trim(),
                    };
                }
                if (!TryParseValue(valText, out var val, out error) || !val.TryFormatLiteral(out _, out error))
                    return null;
                list.Add(new GodotDesignerMapEntry { Key = key, Value = val });
            }
            return list.Count == 0 ? null : list;
        }

        private static bool TryParseValue(string raw, out GodotDesignerConstant value, out string? error)
        {
            value = new GodotDesignerConstant();
            error = null;
            if (raw.Length >= 2 && raw[0] == '"' && raw[raw.Length - 1] == '"')
            {
                if (!TryUnescape(raw.Substring(1, raw.Length - 2), out var text, out error))
                    return false;
                value = new GodotDesignerConstant { Kind = GodotDesignerConstantKind.String, Value = text };
                return true;
            }
            if (raw.Length >= 3 && raw[0] == '\'' && raw[raw.Length - 1] == '\'')
            {
                if (!TryUnescape(raw.Substring(1, raw.Length - 2), out var chText, out error) || chText.Length != 1)
                {
                    error ??= $"字符常量 '{raw}' 必须恰好包含 1 个字符。";
                    return false;
                }
                value = new GodotDesignerConstant { Kind = GodotDesignerConstantKind.Char, Value = chText };
                return true;
            }
            if (raw.StartsWith("enum(", StringComparison.Ordinal) || raw.StartsWith("typeof(", StringComparison.Ordinal))
            {
                var isEnum = raw.StartsWith("enum(", StringComparison.Ordinal);
                var start = raw.IndexOf('(') + 1;
                if (!raw.EndsWith(")", StringComparison.Ordinal))
                {
                    error = $"常量 '{raw}' 缺少右括号。";
                    return false;
                }
                var inner = raw.Substring(start, raw.Length - start - 1).Trim();
                var dot = isEnum ? inner.LastIndexOf('.') : -1;
                value = new GodotDesignerConstant
                {
                    Kind = isEnum ? GodotDesignerConstantKind.Enum : GodotDesignerConstantKind.Type,
                    EnumType = dot < 0 ? null : inner.Substring(0, dot).Trim(),
                    Value = inner.Substring(dot + 1).Trim(),
                };
                return value.TryFormatLiteral(out _, out error);
            }
            if (string.Equals(raw, "null", StringComparison.OrdinalIgnoreCase))
            {
                value = new GodotDesignerConstant { Kind = GodotDesignerConstantKind.Null };
                return true;
            }
            if (string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(raw, "false", StringComparison.OrdinalIgnoreCase))
            {
                value = new GodotDesignerConstant { Kind = GodotDesignerConstantKind.Bool, Value = raw.ToLowerInvariant() };
                return true;
            }
            if (raw.EndsWith("f", StringComparison.OrdinalIgnoreCase) &&
                float.TryParse(raw.Substring(0, raw.Length - 1), NumberStyles.Float, CultureInfo.InvariantCulture, out _))
            {
                value = new GodotDesignerConstant { Kind = GodotDesignerConstantKind.Float, Value = raw.Substring(0, raw.Length - 1) };
                return true;
            }
            if (raw.EndsWith("d", StringComparison.OrdinalIgnoreCase) &&
                double.TryParse(raw.Substring(0, raw.Length - 1), NumberStyles.Float, CultureInfo.InvariantCulture, out _))
            {
                value = new GodotDesignerConstant { Kind = GodotDesignerConstantKind.Double, Value = raw.Substring(0, raw.Length - 1) };
                return true;
            }
            if (raw.EndsWith("L", StringComparison.OrdinalIgnoreCase) &&
                long.TryParse(raw.Substring(0, raw.Length - 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
            {
                value = new GodotDesignerConstant { Kind = GodotDesignerConstantKind.Long, Value = raw.Substring(0, raw.Length - 1) };
                return true;
            }
            if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
            {
                value = new GodotDesignerConstant { Kind = GodotDesignerConstantKind.Int, Value = raw };
                return true;
            }
            if ((raw.IndexOf('.') >= 0 || raw.IndexOf('e') >= 0 || raw.IndexOf('E') >= 0) &&
                double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
            {
                value = new GodotDesignerConstant { Kind = GodotDesignerConstantKind.Double, Value = raw };
                return true;
            }
            value = new GodotDesignerConstant { Kind = GodotDesignerConstantKind.String, Value = raw };
            return true;
        }

        private static bool TryUnescape(string input, out string output, out string? error)
        {
            error = null;
            var sb = new StringBuilder(input.Length);
            for (var i = 0; i < input.Length; i++)
            {
                var c = input[i];
                if (c != '\\')
                {
                    sb.Append(c);
                    continue;
                }
                if (++i >= input.Length)
                {
                    error = $"字面量 '{input}' 末尾存在未闭合的转义符。";
                    output = string.Empty;
                    return false;
                }
                switch (input[i])
                {
                    case '\\': sb.Append('\\'); break;
                    case '"': sb.Append('"'); break;
                    case '\'': sb.Append('\''); break;
                    case 'r': sb.Append('\r'); break;
                    case 'n': sb.Append('\n'); break;
                    case 't': sb.Append('\t'); break;
                    case '0': sb.Append('\0'); break;
                    case 'u':
                        if (i + 4 >= input.Length ||
                            !ushort.TryParse(input.Substring(i + 1, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code))
                        {
                            error = $"字面量 '{input}' 包含无效的 \\u 转义序列。";
                            output = string.Empty;
                            return false;
                        }
                        sb.Append((char)code);
                        i += 4;
                        break;
                    default:
                        error = $"字面量 '{input}' 包含不支持的转义符 '\\{input[i]}'。";
                        output = string.Empty;
                        return false;
                }
            }
            output = sb.ToString();
            return true;
        }
    }
}
#endif
