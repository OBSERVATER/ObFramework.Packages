#if TOOLS
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json.Serialization;
using ObFramework.Editor.Core;

namespace ObFramework.GodotEditor.Designer
{
    internal enum GodotDesignerBindingKind
    {
        Data = 0,
        Command = 1,
        Component = 2,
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

    internal enum GodotDesignerConstantKind
    {
        Null = 0,
        String = 1,
        Bool = 2,
        Int = 3,
        Long = 4,
        Float = 5,
        Double = 6,
        Char = 7,
        Enum = 8,
        Type = 9,
    }

    internal sealed class GodotDesignerConstant
    {
        public GodotDesignerConstantKind Kind { get; set; } = GodotDesignerConstantKind.String;
        public string Value { get; set; } = string.Empty;
        public string? EnumType { get; set; }

        public GodotDesignerConstant Clone() => new()
        {
            Kind = Kind,
            Value = Value ?? string.Empty,
            EnumType = string.IsNullOrEmpty(EnumType) ? null : EnumType,
        };

        public bool TryFormatLiteral(out string literal, out string? error)
        {
            literal = string.Empty;
            error = null;
            var raw = Value ?? string.Empty;
            switch (Kind)
            {
                case GodotDesignerConstantKind.Null:
                    literal = "null";
                    return true;
                case GodotDesignerConstantKind.String:
                    literal = EditorNaming.ToCSharpStringLiteral(raw);
                    return true;
                case GodotDesignerConstantKind.Bool:
                    if (string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase)) { literal = "true"; return true; }
                    if (string.Equals(raw, "false", StringComparison.OrdinalIgnoreCase)) { literal = "false"; return true; }
                    error = $"布尔常量值 '{raw}' 无效，请输入 true 或 false。";
                    return false;
                case GodotDesignerConstantKind.Int:
                    if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var intVal))
                    {
                        literal = intVal.ToString(CultureInfo.InvariantCulture);
                        return true;
                    }
                    error = $"整数常量值 '{raw}' 无效。";
                    return false;
                case GodotDesignerConstantKind.Long:
                    if (long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var longVal))
                    {
                        literal = longVal.ToString(CultureInfo.InvariantCulture) + "L";
                        return true;
                    }
                    error = $"长整数常量值 '{raw}' 无效。";
                    return false;
                case GodotDesignerConstantKind.Float:
                    if (string.Equals(raw, "NaN", StringComparison.OrdinalIgnoreCase)) { literal = "float.NaN"; return true; }
                    if (string.Equals(raw, "Infinity", StringComparison.OrdinalIgnoreCase)) { literal = "float.PositiveInfinity"; return true; }
                    if (string.Equals(raw, "-Infinity", StringComparison.OrdinalIgnoreCase)) { literal = "float.NegativeInfinity"; return true; }
                    if (float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var floatVal) && !float.IsInfinity(floatVal) && !float.IsNaN(floatVal))
                    {
                        literal = floatVal.ToString("R", CultureInfo.InvariantCulture) + "f";
                        return true;
                    }
                    error = $"浮点常量值 '{raw}' 无效。";
                    return false;
                case GodotDesignerConstantKind.Double:
                    if (string.Equals(raw, "NaN", StringComparison.OrdinalIgnoreCase)) { literal = "double.NaN"; return true; }
                    if (string.Equals(raw, "Infinity", StringComparison.OrdinalIgnoreCase)) { literal = "double.PositiveInfinity"; return true; }
                    if (string.Equals(raw, "-Infinity", StringComparison.OrdinalIgnoreCase)) { literal = "double.NegativeInfinity"; return true; }
                    if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var doubleVal) && !double.IsInfinity(doubleVal) && !double.IsNaN(doubleVal))
                    {
                        literal = doubleVal.ToString("R", CultureInfo.InvariantCulture) + "d";
                        return true;
                    }
                    error = $"双精度常量值 '{raw}' 无效。";
                    return false;
                case GodotDesignerConstantKind.Char:
                    if (raw.Length != 1)
                    {
                        error = $"字符常量值 '{raw}' 必须恰好包含 1 个字符。";
                        return false;
                    }
                    literal = raw[0] switch
                    {
                        '\\' => "'\\\\'",
                        '\'' => "'\\''",
                        '\r' => "'\\r'",
                        '\n' => "'\\n'",
                        '\t' => "'\\t'",
                        var c when char.IsControl(c) => $"'\\u{(int)c:X4}'",
                        var c => $"'{c}'",
                    };
                    return true;
                case GodotDesignerConstantKind.Enum:
                    var enumType = (EnumType ?? string.Empty).Trim().Replace("global::", string.Empty);
                    var member = raw.Trim();
                    if (!EditorNaming.IsValidQualifiedName(enumType) || !EditorNaming.IsValidIdentifier(member))
                    {
                        error = $"枚举常量需要合法的枚举类型 '{enumType}' 与成员名 '{member}'。";
                        return false;
                    }
                    literal = $"global::{enumType}.{member}";
                    return true;
                case GodotDesignerConstantKind.Type:
                    var typeName = raw.Trim().Replace("global::", string.Empty);
                    if (!GodotDesignerControlCatalog.IsValidDataTypeSyntax(typeName))
                    {
                        error = $"Type 常量 '{raw}' 不是合法的类型名。";
                        return false;
                    }
                    if (typeName.EndsWith("?", StringComparison.Ordinal))
                    {
                        var core = ViewDeclarations.NormalizeTypeName(typeName.Substring(0, typeName.Length - 1));
                        if (core is "string" or "object")
                        {
                            error = $"typeof(...) 不支持可空引用类型 '{raw}'。";
                            return false;
                        }
                    }
                    literal = $"typeof({GodotDesignerControlCatalog.QualifyType(typeName)})";
                    return true;
                default:
                    error = $"不支持的常量类型 '{Kind}'。";
                    return false;
            }
        }

        [JsonIgnore]
        public string ClrTypeName => Kind switch
        {
            GodotDesignerConstantKind.Null => "null",
            GodotDesignerConstantKind.String => "string",
            GodotDesignerConstantKind.Bool => "bool",
            GodotDesignerConstantKind.Int => "int",
            GodotDesignerConstantKind.Long => "long",
            GodotDesignerConstantKind.Float => "float",
            GodotDesignerConstantKind.Double => "double",
            GodotDesignerConstantKind.Char => "char",
            GodotDesignerConstantKind.Enum => (EnumType ?? string.Empty).Trim().Replace("global::", string.Empty),
            GodotDesignerConstantKind.Type => "System.Type",
            _ => string.Empty,
        };
    }

    internal sealed class GodotDesignerMapEntry
    {
        public GodotDesignerConstant? Key { get; set; }
        public GodotDesignerConstant Value { get; set; } = new();

        public GodotDesignerMapEntry Clone() => new()
        {
            Key = Key?.Clone(),
            Value = (Value ?? new GodotDesignerConstant()).Clone(),
        };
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
        public bool IsComponent { get; set; }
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
        public string? Target { get; set; }
        public string? Format { get; set; }
        public bool Invert { get; set; }
        public GodotDesignerConstant? TrueValue { get; set; }
        public GodotDesignerConstant? FalseValue { get; set; }
        public List<GodotDesignerMapEntry>? Map { get; set; }
        public GodotDesignerConstant? DefaultValue { get; set; }
        public string? Converter { get; set; }
        public string? ConvertBack { get; set; }
        public string? ConverterType { get; set; }
        public bool IsAsync { get; set; }
        public string? CommandParameterType { get; set; }
        public bool AllowConcurrentExecutions { get; set; }
        public bool CancelOnClose { get; set; } = true;
        public string? CanExecute { get; set; }
        public List<string>? CanExecuteDependsOn { get; set; }

        [JsonIgnore] public bool HasExplicitTarget => !string.IsNullOrWhiteSpace(Target);

        [JsonIgnore] public bool HasBoolMap => TrueValue != null || FalseValue != null;

        [JsonIgnore] public bool HasEnumMap => Map != null && Map.Count > 0;

        [JsonIgnore] public bool HasConverter => !string.IsNullOrWhiteSpace(Converter);

        [JsonIgnore] public bool HasConvertBack => !string.IsNullOrWhiteSpace(ConvertBack);

        [JsonIgnore] public bool HasConverterType => !string.IsNullOrWhiteSpace(ConverterType);

        [JsonIgnore] public bool HasDisplayTransform => Invert || HasBoolMap || HasEnumMap || HasConverter;

        [JsonIgnore] public bool HasAnyTransformOrFormat =>
            HasDisplayTransform || HasConvertBack || HasConverterType || DefaultValue != null || !string.IsNullOrEmpty(Format);

        public string EffectiveTargetKey(GodotDesignerControlSpec? spec = null)
        {
            if (Kind == GodotDesignerBindingKind.Component) return "@component";
            if (Kind == GodotDesignerBindingKind.Command) return "@command";
            if (HasExplicitTarget) return Target!.Trim();
            if (spec == null) GodotDesignerControlCatalog.TryGet(ControlType, out spec!);
            return spec?.DefaultTarget ?? "@default";
        }
    }

    internal sealed class GodotDesignerDiagnostic
    {
        public GodotDesignerDiagnostic(
            GodotDesignerSeverity severity,
            string code,
            string message,
            string target = "",
            string? nodePath = null,
            int bindingIndex = -1)
        {
            Severity = severity;
            Code = code;
            Message = message;
            Target = target;
            NodePath = nodePath ?? string.Empty;
            BindingIndex = bindingIndex;
        }

        public GodotDesignerSeverity Severity { get; }
        public string Code { get; }
        public string Message { get; }
        public string Target { get; }
        public string NodePath { get; }
        public int BindingIndex { get; }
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
            string[] supportedDataTypes,
            string? defaultTarget = null,
            string? interactableTarget = null)
        {
            ControlType = controlType;
            SupportsData = supportsData;
            SupportsTwoWay = supportsTwoWay;
            SupportsCommand = supportsCommand;
            DefaultDataType = defaultDataType;
            DefaultMode = defaultMode;
            SupportedTwoWayTypes = supportedTwoWayTypes;
            SupportedDataTypes = supportedDataTypes;
            DefaultTarget = defaultTarget;
            InteractableTarget = interactableTarget;
        }

        public string ControlType { get; }
        public bool SupportsData { get; }
        public bool SupportsTwoWay { get; }
        public bool SupportsCommand { get; }
        public string DefaultDataType { get; }
        public GodotDesignerBindMode DefaultMode { get; }
        public string[] SupportedTwoWayTypes { get; }
        public string[] SupportedDataTypes { get; }
        public string? DefaultTarget { get; }
        public string? InteractableTarget { get; }
    }

    internal static class GodotDesignerControlCatalog
    {
        public static readonly string[] AllDataTypes = { "string", "bool", "int", "float", "double", "long", "decimal" };
        public static readonly string[] CommonTargets = { "Visible", "Modulate", "SelfModulate", "TooltipText", "Disabled", "Editable", "Text", "ButtonPressed", "Value" };

        private static readonly HashSet<string> PrimitiveTypes = new(StringComparer.Ordinal)
        {
            "string", "bool", "int", "float", "double", "long", "decimal",
            "char", "byte", "sbyte", "short", "ushort", "uint", "ulong", "object",
        };

        private static readonly string[] StringTwoWayTypes = { "string", "int", "long", "float", "double", "decimal" };
        private static readonly string[] StringCommandParamTypes = { "string", "int", "long", "float", "double", "decimal", "object" };
        private static readonly string[] BoolTypes = { "bool" };
        private static readonly string[] BoolCommandParamTypes = { "bool", "object" };
        private static readonly string[] NumericTypes = { "float", "int", "double", "long" };
        private static readonly string[] NumericCommandParamTypes = { "float", "int", "double", "long", "object" };
        private static readonly string[] StringDataTypes = { "string", "bool", "int", "float", "double", "long", "decimal" };

        private static readonly Dictionary<string, string> KnownTargetTypes = new(StringComparer.Ordinal)
        {
            ["Visible"] = "bool",
            ["Modulate"] = "Godot.Color",
            ["SelfModulate"] = "Godot.Color",
            ["TooltipText"] = "string",
            ["Disabled"] = "bool",
            ["Editable"] = "bool",
            ["Text"] = "string",
            ["ButtonPressed"] = "bool",
            ["Value"] = "double",
            ["MinValue"] = "double",
            ["MaxValue"] = "double",
            ["PlaceholderText"] = "string",
            ["Secret"] = "bool",
        };

        // Mirrors ObFramework.Generator.Godot/GodotControlResolver.cs and UIBindingPlanner rules.
        private static readonly Dictionary<string, GodotDesignerControlSpec> Specs = new(StringComparer.Ordinal)
        {
            ["AUIComponent"] = new("AUIComponent", false, false, false, "string", GodotDesignerBindMode.OneWay,
                Array.Empty<string>(), Array.Empty<string>()),
            ["Label"] = new("Label", supportsData: true, supportsTwoWay: false, supportsCommand: false,
                "string", GodotDesignerBindMode.OneWay, Array.Empty<string>(), StringDataTypes,
                defaultTarget: "Text"),
            ["RichTextLabel"] = new("RichTextLabel", supportsData: true, supportsTwoWay: false, supportsCommand: false,
                "string", GodotDesignerBindMode.OneWay, Array.Empty<string>(), StringDataTypes,
                defaultTarget: "Text"),
            ["LineEdit"] = new("LineEdit", supportsData: true, supportsTwoWay: true, supportsCommand: true,
                "string", GodotDesignerBindMode.TwoWay, StringTwoWayTypes, StringDataTypes,
                defaultTarget: "Text", interactableTarget: "Editable"),
            ["TextEdit"] = new("TextEdit", supportsData: true, supportsTwoWay: true, supportsCommand: true,
                "string", GodotDesignerBindMode.TwoWay, StringTwoWayTypes, StringDataTypes,
                defaultTarget: "Text", interactableTarget: "Editable"),
            ["HSlider"] = new("HSlider", supportsData: true, supportsTwoWay: true, supportsCommand: true,
                "float", GodotDesignerBindMode.TwoWay, NumericTypes, NumericTypes,
                defaultTarget: "Value", interactableTarget: "Editable"),
            ["VSlider"] = new("VSlider", supportsData: true, supportsTwoWay: true, supportsCommand: true,
                "float", GodotDesignerBindMode.TwoWay, NumericTypes, NumericTypes,
                defaultTarget: "Value", interactableTarget: "Editable"),
            ["CheckBox"] = new("CheckBox", supportsData: true, supportsTwoWay: true, supportsCommand: true,
                "bool", GodotDesignerBindMode.TwoWay, BoolTypes, BoolTypes,
                defaultTarget: "ButtonPressed", interactableTarget: "Disabled"),
            ["CheckButton"] = new("CheckButton", supportsData: true, supportsTwoWay: true, supportsCommand: true,
                "bool", GodotDesignerBindMode.TwoWay, BoolTypes, BoolTypes,
                defaultTarget: "ButtonPressed", interactableTarget: "Disabled"),
            ["Button"] = new("Button", supportsData: false, supportsTwoWay: false, supportsCommand: true,
                "string", GodotDesignerBindMode.OneWay, Array.Empty<string>(), Array.Empty<string>(),
                interactableTarget: "Disabled"),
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

        public static bool IsValidExplicitControlType(string? controlType) =>
            controlType != null && EditorNaming.IsValidIdentifier(controlType);

        public static bool IsSupportedDataType(string? dataType) =>
            dataType != null && Array.IndexOf(AllDataTypes, dataType) >= 0;

        public static bool IsValidDataTypeSyntax(string? dataType)
        {
            if (string.IsNullOrWhiteSpace(dataType))
                return false;
            var normalized = ViewDeclarations.NormalizeTypeName(dataType!.Trim());
            if (normalized.EndsWith("?", StringComparison.Ordinal))
                normalized = normalized.Substring(0, normalized.Length - 1);
            if (PrimitiveTypes.Contains(normalized))
                return true;
            return EditorNaming.IsValidQualifiedName(normalized);
        }

        public static bool IsNullableDataType(string? dataType)
        {
            if (string.IsNullOrWhiteSpace(dataType)) return false;
            var normalized = ViewDeclarations.NormalizeTypeName(dataType!.Trim());
            return normalized.EndsWith("?", StringComparison.Ordinal);
        }

        public static string UnwrapNullable(string dataType)
        {
            var normalized = ViewDeclarations.NormalizeTypeName(dataType.Trim());
            return normalized.EndsWith("?", StringComparison.Ordinal)
                ? normalized.Substring(0, normalized.Length - 1)
                : normalized;
        }

        public static bool IsPrimitiveType(string dataType) =>
            PrimitiveTypes.Contains(ViewDeclarations.NormalizeTypeName(dataType.Trim()));

        public static string QualifyType(string rawType)
        {
            var normalized = ViewDeclarations.NormalizeTypeName(rawType.Trim());
            var nullable = normalized.EndsWith("?", StringComparison.Ordinal);
            var core = nullable ? normalized.Substring(0, normalized.Length - 1) : normalized;
            var formatted = PrimitiveTypes.Contains(core) ? core : "global::" + core;
            return nullable ? formatted + "?" : formatted;
        }

        public static bool TryGetKnownTargetType(string controlType, string targetName, out string targetType)
        {
            if (targetName == "Text" && (controlType == "Label" || controlType == "RichTextLabel" ||
                controlType == "LineEdit" || controlType == "TextEdit" || controlType == "Button" ||
                controlType == "CheckBox" || controlType == "CheckButton"))
            {
                targetType = "string";
                return true;
            }
            if (targetName == "Color" && controlType == "ColorRect")
            {
                targetType = "Godot.Color";
                return true;
            }
            return KnownTargetTypes.TryGetValue(targetName, out targetType!);
        }

        public static bool IsImplicitlyAssignable(string fromType, string toType)
        {
            var from = ViewDeclarations.NormalizeTypeName(fromType);
            var to = ViewDeclarations.NormalizeTypeName(toType);
            if (string.Equals(from, to, StringComparison.Ordinal)) return true;
            if (to == "object" || to == "System.Object") return true;
            if (to.EndsWith("?", StringComparison.Ordinal))
            {
                var underlying = to.Substring(0, to.Length - 1);
                return IsImplicitlyAssignable(from, underlying);
            }
            return (from, to) switch
            {
                ("int", "long" or "float" or "double" or "decimal") => true,
                ("long", "float" or "double" or "decimal") => true,
                ("float", "double") => true,
                ("byte" or "sbyte" or "short" or "ushort", "int" or "long" or "float" or "double" or "decimal") => true,
                ("uint", "long" or "float" or "double" or "decimal") => true,
                ("char", "int" or "long" or "float" or "double" or "decimal") => true,
                _ => false,
            };
        }

        public static string? EmptyToNull(string? text)
        {
            var trimmed = text?.Trim();
            return string.IsNullOrEmpty(trimmed) ? null : trimmed;
        }

        public static string DefaultControlValueType(GodotDesignerControlSpec spec) => spec.ControlType switch
        {
            "CheckBox" or "CheckButton" => "bool",
            "HSlider" or "VSlider" => "float",
            _ => "string",
        };

        public static string? ExpectedTargetType(GodotDesignerBindingEntry entry, GodotDesignerControlSpec? spec, bool isBuiltIn)
        {
            if (entry.HasExplicitTarget)
                return TryGetKnownTargetType(entry.ControlType, entry.Target!.Trim(), out var known) ? known : null;
            return isBuiltIn && spec != null ? DefaultControlValueType(spec) : null;
        }

        public static string FormatUnobservableHint(string memberName, IReadOnlyDictionary<string, List<string>> notifyPropertySources) =>
            notifyPropertySources.TryGetValue(memberName, out var sources) && sources.Count > 0
                ? $"成员 '{memberName}' 为普通属性，当前由 {string.Join(", ", sources)} 通过 [NotifyPropertyChangedFor] 通知刷新；其他修改路径需显式调用 NotifyPropertyChanged 或 RefreshBindings()。"
                : $"成员 '{memberName}' 不是 [ObservableProperty] 或 BindableProperty，变化不会自动刷新 UI；需显式调用 NotifyPropertyChanged(nameof({memberName}))、标注 [NotifyPropertyChangedFor] 或调用 RefreshBindings()/重绑。";

        public static bool IsUsableCanExecuteMethod(ViewDeclarations.MethodSignature sig) =>
            !sig.IsStatic && !sig.IsGeneric && !sig.HasUnsupportedModifier && sig.ReturnsBool &&
            sig.ParameterTypes.Count <= 1 && (sig.ParameterTypes.Count == 0 || !sig.IsOut[0]);

        public static bool IsUsableConverterMethod(ViewDeclarations.MethodSignature sig, bool requireStatic)
        {
            if (sig.IsGeneric || sig.HasUnsupportedModifier || (requireStatic && (!sig.IsStatic || !sig.IsPublicOrInternal)))
                return false;
            if (sig.ParameterTypes.Count == 1)
                return !sig.IsOut[0] && sig.ReturnType != "void";
            return sig.ParameterTypes.Count == 2 && !sig.IsOut[0] && sig.IsOut[1] && sig.ReturnsBool;
        }

        public static bool IsCommandParameterSupported(GodotDesignerControlSpec spec, string paramType)
        {
            var normalized = ViewDeclarations.NormalizeTypeName(paramType);
            if (spec.ControlType is "LineEdit" or "TextEdit")
                return Array.IndexOf(StringCommandParamTypes, normalized) >= 0;
            if (spec.ControlType is "CheckBox" or "CheckButton")
                return Array.IndexOf(BoolCommandParamTypes, normalized) >= 0;
            if (spec.ControlType is "HSlider" or "VSlider")
                return Array.IndexOf(NumericCommandParamTypes, normalized) >= 0;
            return false;
        }

        public static bool SupportsCommandEventValue(GodotDesignerControlSpec spec) =>
            spec.ControlType is "LineEdit" or "TextEdit" or "CheckBox" or "CheckButton" or "HSlider" or "VSlider";

        public static string DefaultFieldName(string nodeName)
        {
            var camel = EditorNaming.DefaultFieldName(nodeName);
            return "_" + camel;
        }

        public static GodotDesignerBindingEntry CreateDefaultEntry(string nodePath, string nodeName, string controlType)
        {
            if (!TryGet(controlType, out var spec))
                throw new NotSupportedException($"Unsupported Godot control type: {controlType}");

            if (controlType == "AUIComponent")
                return new GodotDesignerBindingEntry
                {
                    NodePath = nodePath, ControlType = controlType, FieldName = DefaultFieldName(nodeName),
                    Kind = GodotDesignerBindingKind.Component,
                };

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

        public static string DefaultInitializer(string dataType) =>
            ViewDeclarations.NormalizeTypeName(dataType) == "string" ? "string.Empty" : string.Empty;
    }

    internal static class GodotDesignerCdeRules
    {
        // Mirrors ObFramework.Generator.Integrated.CDE.CdeSourceRules.GetPropertyName so the
        // Designer never emits a backing field whose generated property name diverges from CDE.
        public static string? GetPropertyName(string? fieldName) =>
            ViewDeclarations.PropertyName(fieldName ?? string.Empty);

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
            return EditorNaming.TryResolveCommandNames(rawName, out methodName, out commandName);
        }
    }
}
#endif
