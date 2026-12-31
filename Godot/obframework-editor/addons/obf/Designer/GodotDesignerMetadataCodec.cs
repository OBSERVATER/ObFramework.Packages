#if TOOLS
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ObFramework.GodotEditor.Designer
{
    /// <summary>
    /// Serializes designer bindings into a single deterministic JSON payload stored in the
    /// Window root node's Godot metadata (<c>metadata/obf_ui_designer</c>).
    /// No sidecar JSON files are written; bindings travel directly with the native .tscn scene.
    /// </summary>
    internal static class GodotDesignerMetadataCodec
    {
        public const string MetadataKey = "obf_ui_designer";

        private static readonly JsonSerializerOptions SerializerOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = false,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            Converters = { new JsonStringEnumConverter() },
        };

        private static readonly JsonSerializerOptions DeserializerOptions = new()
        {
            PropertyNameCaseInsensitive = true,
            Converters = { new JsonStringEnumConverter() },
        };

        public static string Serialize(GodotDesignerConfig config)
        {
            if (config == null)
                throw new ArgumentNullException(nameof(config));
            var normalized = Clone(config);
            normalized.Version = GodotDesignerConfig.CurrentVersion;
            return JsonSerializer.Serialize(normalized, SerializerOptions);
        }

        public static bool TryDeserialize(string? raw, out GodotDesignerConfig config, out string? error)
        {
            config = new GodotDesignerConfig();
            error = null;
            if (string.IsNullOrWhiteSpace(raw))
            {
                error = "绑定配置元数据为空。";
                return false;
            }

            try
            {
                var parsed = JsonSerializer.Deserialize<GodotDesignerConfig>(raw!, DeserializerOptions);
                if (parsed == null)
                {
                    error = "绑定配置元数据无法解析。";
                    return false;
                }
                if (parsed.Version <= 0 || parsed.Version > GodotDesignerConfig.CurrentVersion)
                {
                    error = $"不支持的绑定配置版本: {parsed.Version}（当前支持版本 {GodotDesignerConfig.CurrentVersion}）。";
                    return false;
                }

                parsed.Namespace ??= string.Empty;
                parsed.ViewName ??= string.Empty;
                parsed.WindowName ??= string.Empty;
                parsed.ContractName ??= string.Empty;
                parsed.ArchitectureType ??= string.Empty;
                parsed.Level ??= "Common";
                parsed.ScriptDirectory ??= "UI";
                parsed.Bindings ??= new List<GodotDesignerBindingEntry>();

                foreach (var entry in parsed.Bindings)
                {
                    if (entry == null)
                    {
                        error = "绑定配置包含空条目。";
                        return false;
                    }
                    if (!NormalizeEntry(entry, out error))
                        return false;
                }

                config = parsed;
                return true;
            }
            catch (JsonException ex)
            {
                error = $"绑定配置元数据 JSON 无效: {ex.Message}";
                return false;
            }
        }

        private static bool NormalizeEntry(GodotDesignerBindingEntry entry, out string? error)
        {
            error = null;
            entry.NodePath ??= string.Empty;
            entry.ControlType ??= string.Empty;
            entry.FieldName ??= string.Empty;
            entry.MemberName ??= string.Empty;
            entry.DataType ??= "string";
            entry.Target = EmptyToNull(entry.Target);
            entry.Format = string.IsNullOrEmpty(entry.Format) ? null : entry.Format;
            entry.Converter = EmptyToNull(entry.Converter);
            entry.ConvertBack = EmptyToNull(entry.ConvertBack);
            entry.ConverterType = EmptyToNull(entry.ConverterType);
            entry.CommandParameterType = EmptyToNull(entry.CommandParameterType);
            entry.CanExecute = EmptyToNull(entry.CanExecute);

            if (entry.Map != null)
            {
                if (entry.Map.Any(item => item == null || item.Value == null))
                {
                    error = $"节点 '{entry.NodePath}' 的 Map 包含空条目。";
                    return false;
                }
                if (entry.Map.Count == 0)
                    entry.Map = null;
            }

            if (entry.CanExecuteDependsOn != null)
            {
                if (entry.CanExecuteDependsOn.Any(item => item == null))
                {
                    error = $"节点 '{entry.NodePath}' 的 CanExecuteDependsOn 包含空条目。";
                    return false;
                }
                entry.CanExecuteDependsOn = NormalizeDistinctList(entry.CanExecuteDependsOn);
            }

            return true;
        }

        public static GodotDesignerConfig Clone(GodotDesignerConfig source)
        {
            var copy = new GodotDesignerConfig
            {
                Version = source.Version,
                IsComponent = source.IsComponent,
                Namespace = source.Namespace ?? string.Empty,
                ViewName = source.ViewName ?? string.Empty,
                WindowName = source.WindowName ?? string.Empty,
                ContractName = source.ContractName ?? string.Empty,
                ArchitectureType = source.ArchitectureType ?? string.Empty,
                Level = source.Level ?? "Common",
                ScriptDirectory = source.ScriptDirectory ?? "UI",
                Bindings = new List<GodotDesignerBindingEntry>(source.Bindings?.Count ?? 0),
            };
            if (source.Bindings != null)
            {
                foreach (var entry in source.Bindings)
                {
                    if (entry == null)
                        continue;
                    copy.Bindings.Add(CloneEntry(entry));
                }
            }
            return copy;
        }

        public static GodotDesignerBindingEntry CloneEntry(GodotDesignerBindingEntry entry) => new()
        {
            NodePath = entry.NodePath ?? string.Empty,
            ControlType = entry.ControlType ?? string.Empty,
            FieldName = entry.FieldName ?? string.Empty,
            Kind = entry.Kind,
            MemberName = entry.MemberName ?? string.Empty,
            DataType = entry.DataType ?? "string",
            Mode = entry.Mode,
            Target = EmptyToNull(entry.Target),
            Format = string.IsNullOrEmpty(entry.Format) ? null : entry.Format,
            Invert = entry.Invert,
            TrueValue = entry.TrueValue?.Clone(),
            FalseValue = entry.FalseValue?.Clone(),
            Map = entry.Map != null && entry.Map.Count > 0
                ? entry.Map.Where(m => m != null).Select(m => m.Clone()).ToList()
                : null,
            DefaultValue = entry.DefaultValue?.Clone(),
            Converter = EmptyToNull(entry.Converter),
            ConvertBack = EmptyToNull(entry.ConvertBack),
            ConverterType = EmptyToNull(entry.ConverterType),
            IsAsync = entry.IsAsync,
            CommandParameterType = EmptyToNull(entry.CommandParameterType),
            AllowConcurrentExecutions = entry.AllowConcurrentExecutions,
            CancelOnClose = entry.CancelOnClose,
            CanExecute = EmptyToNull(entry.CanExecute),
            CanExecuteDependsOn = NormalizeDistinctList(entry.CanExecuteDependsOn),
        };

        private static string? EmptyToNull(string? value)
        {
            var trimmed = value?.Trim();
            return string.IsNullOrEmpty(trimmed) ? null : trimmed;
        }

        private static List<string>? NormalizeDistinctList(List<string>? values)
        {
            if (values == null || values.Count == 0)
                return null;
            var distinct = values
                .Where(v => !string.IsNullOrWhiteSpace(v))
                .Select(v => v.Trim())
                .Distinct(StringComparer.Ordinal)
                .ToList();
            return distinct.Count == 0 ? null : distinct;
        }
    }
}
#endif
