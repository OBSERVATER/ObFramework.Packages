#if TOOLS
#nullable enable
using System;
using System.Collections.Generic;
using ObFramework.Editor.Core;

namespace ObFramework.GodotEditor.Designer
{
    internal enum GodotDesignerBindingKind
    {
        Data = 0,
        Command = 1,
    }

    internal enum GodotDesignerBindMode
    {
        OneWay = 0,
        TwoWay = 1,
    }

    internal enum GodotDesignerSeverity
    {
        Info = 0,
        Warning = 1,
        Error = 2,
    }

    internal sealed class GodotDesignerConfig
    {
        public const int CurrentVersion = 1;

        public int Version { get; set; } = CurrentVersion;
        public string Namespace { get; set; } = "Game.UI";
        public string ViewName { get; set; } = string.Empty;
        public string WindowName { get; set; } = string.Empty;
        public string ContractName { get; set; } = string.Empty;
        public string ArchitectureType { get; set; } = string.Empty;
        public string Level { get; set; } = "Common";
        public string ScriptDirectory { get; set; } = "UI";
        public List<GodotDesignerBindingEntry> Bindings { get; set; } = new();
    }

    internal sealed class GodotDesignerBindingEntry
    {
        public string NodePath { get; set; } = string.Empty;
        public string ControlType { get; set; } = string.Empty;
        public string FieldName { get; set; } = string.Empty;
        public GodotDesignerBindingKind Kind { get; set; } = GodotDesignerBindingKind.Data;
        public string MemberName { get; set; } = string.Empty;
        public string DataType { get; set; } = "string";
        public GodotDesignerBindMode Mode { get; set; } = GodotDesignerBindMode.OneWay;
        public string? Format { get; set; }
    }

    internal sealed class GodotDesignerDiagnostic
    {
        public GodotDesignerDiagnostic(GodotDesignerSeverity severity, string code, string message, string target = "")
        {
            Severity = severity;
            Code = code;
            Message = message;
            Target = target;
        }

        public GodotDesignerSeverity Severity { get; }
        public string Code { get; }
        public string Message { get; }
        public string Target { get; }
        public bool IsError => Severity == GodotDesignerSeverity.Error;

        public override string ToString() =>
            string.IsNullOrEmpty(Target)
                ? $"[{Severity}] {Code}: {Message}"
                : $"[{Severity}] {Code} ({Target}): {Message}";
    }

    internal sealed class GodotDesignerSceneNodeInfo
    {
        public GodotDesignerSceneNodeInfo(string nodePath, string controlType)
        {
            NodePath = nodePath;
            ControlType = controlType;
        }

        public string NodePath { get; }
        public string ControlType { get; }
    }

    internal sealed class GodotDesignerControlSpec
    {
        public GodotDesignerControlSpec(
            string controlType,
            bool supportsData,
            bool supportsTwoWay,
            bool supportsCommand,
            string defaultDataType,
            GodotDesignerBindMode defaultMode,
            string[] supportedTwoWayTypes,
            string[] supportedDataTypes)
        {
            ControlType = controlType;
            SupportsData = supportsData;
            SupportsTwoWay = supportsTwoWay;
            SupportsCommand = supportsCommand;
            DefaultDataType = defaultDataType;
            DefaultMode = defaultMode;
            SupportedTwoWayTypes = supportedTwoWayTypes;
            SupportedDataTypes = supportedDataTypes;
        }

        public string ControlType { get; }
        public bool SupportsData { get; }
        public bool SupportsTwoWay { get; }
        public bool SupportsCommand { get; }
        public string DefaultDataType { get; }
        public GodotDesignerBindMode DefaultMode { get; }
        public string[] SupportedTwoWayTypes { get; }
        public string[] SupportedDataTypes { get; }
    }

    internal static class GodotDesignerControlCatalog
    {
        public static readonly string[] AllDataTypes = { "string", "bool", "int", "float", "double", "long" };

        private static readonly string[] StringTwoWayTypes = { "string", "int", "long", "float", "double", "decimal" };
        private static readonly string[] BoolTypes = { "bool" };
        private static readonly string[] NumericTypes = { "float", "int", "double", "long" };

        // Mirrors ObFramework.Generator.Godot/GodotControlResolver.cs and UIBindingPlanner rules.
        private static readonly Dictionary<string, GodotDesignerControlSpec> Specs = new(StringComparer.Ordinal)
        {
            ["Label"] = new("Label", supportsData: true, supportsTwoWay: false, supportsCommand: false,
                "string", GodotDesignerBindMode.OneWay, Array.Empty<string>(), AllDataTypes),
            ["RichTextLabel"] = new("RichTextLabel", supportsData: true, supportsTwoWay: false, supportsCommand: false,
                "string", GodotDesignerBindMode.OneWay, Array.Empty<string>(), AllDataTypes),
            ["LineEdit"] = new("LineEdit", supportsData: true, supportsTwoWay: true, supportsCommand: false,
                "string", GodotDesignerBindMode.TwoWay, StringTwoWayTypes, AllDataTypes),
            ["TextEdit"] = new("TextEdit", supportsData: true, supportsTwoWay: true, supportsCommand: false,
                "string", GodotDesignerBindMode.TwoWay, StringTwoWayTypes, AllDataTypes),
            ["HSlider"] = new("HSlider", supportsData: true, supportsTwoWay: true, supportsCommand: false,
                "float", GodotDesignerBindMode.TwoWay, NumericTypes, NumericTypes),
            ["VSlider"] = new("VSlider", supportsData: true, supportsTwoWay: true, supportsCommand: false,
                "float", GodotDesignerBindMode.TwoWay, NumericTypes, NumericTypes),
            ["CheckBox"] = new("CheckBox", supportsData: true, supportsTwoWay: true, supportsCommand: false,
                "bool", GodotDesignerBindMode.TwoWay, BoolTypes, BoolTypes),
            ["CheckButton"] = new("CheckButton", supportsData: true, supportsTwoWay: true, supportsCommand: false,
                "bool", GodotDesignerBindMode.TwoWay, BoolTypes, BoolTypes),
            ["Button"] = new("Button", supportsData: false, supportsTwoWay: false, supportsCommand: true,
                "string", GodotDesignerBindMode.OneWay, Array.Empty<string>(), Array.Empty<string>()),
        };

        public static bool TryGet(string? controlType, out GodotDesignerControlSpec spec)
        {
            if (controlType != null && Specs.TryGetValue(controlType, out var found))
            {
                spec = found;
                return true;
            }
            spec = null!;
            return false;
        }

        public static bool IsSupportedControl(string? controlType) =>
            controlType != null && Specs.ContainsKey(controlType);

        public static bool IsSupportedDataType(string? dataType) =>
            dataType != null && Array.IndexOf(AllDataTypes, dataType) >= 0;

        public static string DefaultFieldName(string nodeName)
        {
            var camel = EditorNaming.DefaultFieldName(nodeName);
            return "_" + camel;
        }

        public static GodotDesignerBindingEntry CreateDefaultEntry(string nodePath, string nodeName, string controlType)
        {
            if (!TryGet(controlType, out var spec))
                throw new NotSupportedException($"Unsupported Godot control type: {controlType}");

            if (spec.SupportsCommand && !spec.SupportsData)
            {
                return new GodotDesignerBindingEntry
                {
                    NodePath = nodePath,
                    ControlType = controlType,
                    FieldName = DefaultFieldName(nodeName),
                    Kind = GodotDesignerBindingKind.Command,
                    MemberName = EditorNaming.DefaultCommandName(nodeName),
                    DataType = "string",
                    Mode = GodotDesignerBindMode.OneWay,
                };
            }

            return new GodotDesignerBindingEntry
            {
                NodePath = nodePath,
                ControlType = controlType,
                FieldName = DefaultFieldName(nodeName),
                Kind = GodotDesignerBindingKind.Data,
                MemberName = EditorNaming.DefaultViewMemberName(nodeName),
                DataType = spec.DefaultDataType,
                Mode = spec.DefaultMode,
            };
        }

        public static string DefaultInitializer(string dataType) => dataType switch
        {
            "string" => "string.Empty",
            _ => string.Empty,
        };
    }

    internal static class GodotDesignerCdeRules
    {
        // Mirrors ObFramework.Generator.Integrated.CDE.CdeSourceRules.GetPropertyName so the
        // Designer never emits a backing field whose generated property name diverges from CDE.
        public static string? GetPropertyName(string? fieldName)
        {
            var name = fieldName ?? string.Empty;
            var index = 0;
            while (index < name.Length && name[index] == '_')
                index++;
            name = name.Substring(index);
            if (name.Length > 2 && name[0] == 'm' && name[1] == '_')
                name = name.Substring(2);
            index = 0;
            while (index < name.Length && name[index] == '_')
                index++;
            name = name.Substring(index);
            if (name.Length == 0)
                return null;
            name = char.ToUpperInvariant(name[0]) + name.Substring(1);
            return EditorNaming.IsValidIdentifier(name) ? name : null;
        }

        public static bool TryBuildBackingFieldName(string propertyName, out string fieldName, out string? error)
        {
            fieldName = string.Empty;
            error = null;
            if (!EditorNaming.IsValidIdentifier(propertyName))
            {
                error = $"属性名 '{propertyName}' 不是合法的 C# 标识符。";
                return false;
            }
            if (char.IsLower(propertyName[0]))
            {
                error = $"属性名 '{propertyName}' 必须以大写字母或 '_' 开头，以匹配 [ObservableProperty] 生成规则。";
                return false;
            }

            var candidate = "_" + char.ToLowerInvariant(propertyName[0]) + propertyName.Substring(1);
            var derived = GetPropertyName(candidate);
            if (!string.Equals(derived, propertyName, StringComparison.Ordinal))
            {
                error = $"属性名 '{propertyName}' 与 [ObservableProperty] 后备字段命名规则冲突（推导结果 '{derived ?? "<invalid>"}'）。";
                return false;
            }

            fieldName = candidate;
            return true;
        }

        public static bool TryResolveCommandNames(string rawName, out string methodName, out string commandName)
        {
            methodName = string.Empty;
            commandName = string.Empty;
            if (!EditorNaming.TryResolveCommandNames(rawName, out var resolvedMethod, out var resolvedCommand))
                return false;
            // Reject Async suffix inside Ticket #15 minimal stub generation only if needed — keep simple sync stub naming.
            if (resolvedMethod.EndsWith("Async", StringComparison.Ordinal) && resolvedMethod.Length > "Async".Length)
                return false;
            methodName = resolvedMethod;
            commandName = resolvedCommand;
            return true;
        }
    }
}
#endif
