#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace ObFramework.Editor.Core
{
    /// <summary>
    /// Source-only index shared by both editors. The installed add-ons cannot reference Roslyn.
    /// Read just the named top-level partial type, skipping bodies, initializers and nested scopes.
    /// An unknown declaration still reserves its name, but cannot satisfy a binding.
    /// </summary>
    internal sealed class ViewDeclarations
    {
        internal enum ObservabilityKind
        {
            Unknown = 0,
            Observable = 1,
            ComputedObservable = 2,
            BindableProperty = 3,
            Unobservable = 4,
        }

        internal sealed class BoundAttributeInfo
        {
            public string Source = string.Empty;
            public string? Target;
            public bool IsCommand;
            public bool TwoWay;
        }

        internal sealed class MethodSignature
        {
            public string Name = string.Empty;
            public string ReturnType = string.Empty;
            public readonly List<string> ParameterTypes = new List<string>();
            public readonly List<bool> IsOut = new List<bool>();
            public bool HasUnsupportedModifier;
            public bool IsStatic;
            public bool IsPrivate;
            public bool IsPublicOrInternal;
            public bool IsGeneric;
            public bool ReturnsBool => ReturnType == "bool";
        }

        internal sealed class Member
        {
            public string Type = string.Empty;
            public bool Readable;
            public bool Writable;
            public bool Command;
            public string SourceName = string.Empty;
            public ObservabilityKind Observability;
            public string? ParameterType;
            public bool IsAsync;
            public string? CanExecute;
            public bool AllowConcurrentExecutions;
            public bool CancelOnClose = true;
            public List<string>? NotifyCanExecuteChangedFor;
            public List<string>? NotifyPropertyChangedFor;

            public bool Matches(string? type, bool twoWay) =>
                Readable && (type == null ? Command && ParameterType == null : !Command && Type == type && (!twoWay || Writable));

            public bool MatchesCommand(string? parameterType) =>
                Readable && Command && string.Equals(ParameterType, parameterType, StringComparison.Ordinal);
        }

        private readonly string _namespace;
        private readonly string _name;
        private readonly string? _contract;

        // Resolve member types in the containing class before searching its namespace.
        public IEnumerable<string> MemberTypeCandidates(string typeName)
        {
            var scope = _namespace.Length == 0 ? _name : _namespace + "." + _name;
            while (scope.Length > 0)
            {
                yield return scope + "." + typeName;
                var dot = scope.LastIndexOf('.');
                if (dot < 0) break;
                scope = scope.Substring(0, dot);
            }
            yield return typeName;
        }

        private readonly bool _requirePartialClass;
        public readonly Dictionary<string, Member> Members = new Dictionary<string, Member>(StringComparer.Ordinal);
        public readonly HashSet<string> Hooks = new HashSet<string>(StringComparer.Ordinal);
        public readonly Dictionary<string, List<string>> Bindings = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        public readonly Dictionary<string, List<BoundAttributeInfo>> BoundAttributes = new Dictionary<string, List<BoundAttributeInfo>>(StringComparer.Ordinal);
        public readonly HashSet<string> ComponentFields = new HashSet<string>(StringComparer.Ordinal);
        public readonly HashSet<string> TwoWaySources = new HashSet<string>(StringComparer.Ordinal);
        public readonly Dictionary<string, List<MethodSignature>> Methods = new Dictionary<string, List<MethodSignature>>(StringComparer.Ordinal);
        public readonly Dictionary<string, List<string>> NotifyCommandSources = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        public readonly Dictionary<string, List<string>> NotifyPropertySources = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        public string? UiBase { get; private set; }
        public bool IsValueType { get; private set; }
        public bool ImplementsNotifyPropertyChanged { get; private set; }
        public bool NonPartialContract { get; private set; }
        public bool HasContract { get; private set; }
        public bool OverridesReady { get; private set; }
        public string? Error { get; private set; }
        public int BodyStart { get; private set; }
        public int BodyEnd { get; private set; }

        public ViewDeclarations(string ns, string name, string? contract = null, bool requirePartialClass = true)
        {
            _namespace = ns;
            _name = name;
            _contract = contract;
            _requirePartialClass = requirePartialClass;
        }

        public static string? PropertyName(string field)
        {
            var name = field.TrimStart('_');
            if (name.Length > 2 && name.StartsWith("m_", StringComparison.Ordinal))
                name = name.Substring(2).TrimStart('_');
            if (name.Length == 0) return null;
            name = char.ToUpperInvariant(name[0]) + name.Substring(1);
            return EditorNaming.IsValidIdentifier(name) ? name : null;
        }

        // Limit discovery to the project's source tree. Neither compiler output nor a linked
        // directory outside the project is evidence for a declaration in this assembly.
        public static IEnumerable<string> OtherSources(string root, IEnumerable<string> excluded, params string[] names)
        {
            var skip = new HashSet<string>(excluded.Select(Path.GetFullPath), StringComparer.OrdinalIgnoreCase);
            var dirs = new Stack<string>();
            dirs.Push(root);
            while (dirs.Count > 0)
            {
                var folder = dirs.Pop();
                foreach (var dir in new DirectoryInfo(folder).EnumerateDirectories())
                {
                    if ((dir.Attributes & FileAttributes.ReparsePoint) != 0 || dir.Name.StartsWith(".", StringComparison.Ordinal)
                        || dir.Name == "bin" || dir.Name == "obj" || dir.Name == "Library" || dir.Name == "Temp")
                        continue;
                    dirs.Push(dir.FullName);
                }
                foreach (var file in Directory.EnumerateFiles(folder, "*.cs"))
                {
                    if (skip.Contains(Path.GetFullPath(file))) continue;
                    var source = File.ReadAllText(file);
                    if (names.Length == 0 || names.Any(name => source.IndexOf(name, StringComparison.Ordinal) >= 0))
                        yield return source;
                }
            }
        }

        public bool Add(string? source, ViewDeclarations? companion = null)
        {
            if (string.IsNullOrEmpty(source)) return false;
            var reader = new Reader(this, source!);
            var found = reader.Read();
            if (companion != null && source!.Contains(companion._name))
                reader.ReadCompanion(companion);
            return found;
        }

        private Member Reserve(string name)
        {
            var member = new Member { SourceName = name };
            if (Members.TryGetValue(name, out var other))
            {
                other.Readable = false;
                Hooks.Remove(name);
                return member;
            }
            Members.Add(name, member);
            return member;
        }

        internal static string NormalizeTypeName(string rawType)
        {
            var type = rawType.Replace("global::", string.Empty).Replace(" ", string.Empty);
            if (type.StartsWith("System.Nullable<", StringComparison.Ordinal) && type.EndsWith(">", StringComparison.Ordinal))
                return NormalizeTypeName(type.Substring("System.Nullable<".Length, type.Length - "System.Nullable<".Length - 1)) + "?";
            if (type.StartsWith("Nullable<", StringComparison.Ordinal) && type.EndsWith(">", StringComparison.Ordinal))
                return NormalizeTypeName(type.Substring("Nullable<".Length, type.Length - "Nullable<".Length - 1)) + "?";
            return type switch
            {
                "String" or "System.String" or "string?" or "String?" or "System.String?" => "string",
                "Int32" or "System.Int32" => "int",
                "Int64" or "System.Int64" => "long",
                "Boolean" or "System.Boolean" => "bool",
                "Single" or "System.Single" => "float",
                "Double" or "System.Double" => "double",
                "Decimal" or "System.Decimal" => "decimal",
                "Object" or "System.Object" or "object?" or "Object?" or "System.Object?" => "object",
                "Char" or "System.Char" => "char",
                "Byte" or "System.Byte" => "byte",
                "SByte" or "System.SByte" => "sbyte",
                "Int16" or "System.Int16" => "short",
                "UInt16" or "System.UInt16" => "ushort",
                "UInt32" or "System.UInt32" => "uint",
                "UInt64" or "System.UInt64" => "ulong",
                _ when type.EndsWith("?", StringComparison.Ordinal) => NormalizeTypeName(type.Substring(0, type.Length - 1)) + "?",
                _ => type
            };
        }

        private static void Data(Member member, string type, bool readable, bool writable,
            ObservabilityKind fallbackObservability = ObservabilityKind.Unobservable)
        {
            var trimmed = type.TrimEnd('?');
            var angle = trimmed.IndexOf('<');
            var observability = fallbackObservability;
            if (angle > 0 && trimmed.EndsWith(">", StringComparison.Ordinal))
            {
                var wrapper = trimmed.Substring(0, angle);
                if (wrapper.StartsWith("ObFramework.Core.", StringComparison.Ordinal))
                    wrapper = wrapper.Substring("ObFramework.Core.".Length);
                if (wrapper == "BindableProperty" || wrapper == "IBindableProperty" || wrapper == "IReadonlyBindableProperty")
                {
                    type = trimmed.Substring(angle + 1, trimmed.LastIndexOf('>') - angle - 1);
                    writable = wrapper != "IReadonlyBindableProperty";
                    observability = ObservabilityKind.BindableProperty;
                }
            }
            member.Type = NormalizeTypeName(type);
            member.Readable = readable;
            member.Writable = writable;
            member.Observability = observability;
        }

        private static void RecordSource(Dictionary<string, List<string>> map, string target, string source)
        {
            if (!map.TryGetValue(target, out var list))
                map.Add(target, list = new List<string>());
            if (!list.Contains(source))
                list.Add(source);
        }

        private sealed class Reader
        {
            // Tokenize once. Balanced ranges make skipping attributes, method bodies, and
            // initializers independent of their formatting and contents.
            private static readonly Regex Lex = new Regex(
                @"//[^\n]*|/\*[\s\S]*?\*/|#[^\n]*|\$?@""(?:""""|[^""])*""|@?\$?""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'|@?\w+|=>|::|\S",
                RegexOptions.CultureInvariant);
            private static readonly HashSet<string> Modifiers = new HashSet<string>
            {
                "public", "internal", "protected", "private", "readonly", "static", "const", "virtual",
                "override", "sealed", "abstract", "async", "new", "volatile", "unsafe", "partial", "extern"
            };
            private ViewDeclarations _owner;
            private readonly List<string> _tokens = new List<string>();
            private readonly List<int> _positions = new List<int>();
            private readonly Dictionary<int, int> _ends = new Dictionary<int, int>();
            private readonly Dictionary<string, string> _aliases = new Dictionary<string, string>();
            private readonly HashSet<int> _conditional = new HashSet<int>();
            private bool _found;
            private bool _unbalanced;
            private string At(int i) => i < 0 || i >= _tokens.Count ? "" : _tokens[i];
            private int Next(int i) => _ends.TryGetValue(i, out var end) ? end + 1 : i + 1;
            private string Join(int i, int end) => string.Concat(_tokens.GetRange(i, end - i)).Replace("global::", "");

            public Reader(ViewDeclarations owner, string source)
            {
                _owner = owner;
                var stack = new Stack<int>();
                var conditions = 0;
                foreach (Match match in Lex.Matches(source))
                {
                    var token = match.Value;
                    if (token[0] == '#')
                    {
                        var directive = token.Substring(1).TrimStart();
                        if (directive.StartsWith("if", StringComparison.Ordinal)) conditions++;
                        if (directive.StartsWith("endif", StringComparison.Ordinal)) conditions--;
                        continue;
                    }
                    if (token[0] == '/' && token.Length > 1) continue;
                    if (conditions != 0) _conditional.Add(_tokens.Count);
                    if (token == "{" || token == "[" || token == "(") stack.Push(_tokens.Count);
                    if (token == "}" || token == "]" || token == ")")
                    {
                        if (stack.Count == 0) _unbalanced = true;
                        else
                        {
                            var open = stack.Pop();
                            _unbalanced |= At(open) != (token == "}" ? "{" : token == "]" ? "[" : "(");
                            _ends[open] = _tokens.Count;
                        }
                    }
                    _positions.Add(match.Index);
                    _tokens.Add(token.TrimStart('@'));
                }
                _unbalanced |= stack.Count != 0;
            }

            public void ReadCompanion(ViewDeclarations companion)
            {
                _owner = companion;
                _aliases.Clear();
                _found = false;
                Read();
            }

            public bool Read()
            {
                Scope(0, _tokens.Count, "");
                if (_found && _unbalanced) _owner.Error = "Unbalanced declarations in " + _owner._name;
                return _found;
            }

            private void Scope(int start, int end, string ns)
            {
                for (var i = start; i < end; i = Next(i))
                {
                    if (At(i) == "using" && At(i + 2) == "=")
                    {
                        var j = i + 3;
                        while (j < end && At(j) != ";") j++;
                        _aliases[At(i + 1)] = Join(i + 3, j);
                        i = j;
                    }
                    else if (At(i) == "namespace")
                    {
                        var j = i + 1;
                        while (j < end && At(j) != "{" && At(j) != ";") j++;
                        var child = (ns.Length > 0 ? ns + "." : "") + Join(i + 1, j);
                        if (At(j) == ";") ns = child;
                        else Scope(j + 1, Next(j) - 1, child);
                        i = j;
                    }
                    else if (ns == _owner._namespace && At(i) == "interface" && At(i + 1) == _owner._contract)
                    {
                        _owner.HasContract = true;
                        _owner.NonPartialContract |= At(i - 1) != "partial";
                    }
                    else if (ns == _owner._namespace && At(i + 1) == _owner._name &&
                             (At(i) == "class" || At(i) == "struct" || At(i) == "interface" || At(i) == "record"))
                    {
                        _found = true;
                        if (_conditional.Contains(i)) _owner.Error = "Conditional type " + _owner._name;
                        if (_owner._requirePartialClass)
                        {
                            if (At(i) != "class" || At(i - 1) != "partial" || At(i + 2) == "<")
                                _owner.Error = "Expected partial class " + _owner._name;
                        }
                        else if ((At(i) != "class" && At(i) != "struct") || At(i + 2) == "<")
                        {
                            _owner.Error = "Expected non-generic class or struct " + _owner._name;
                        }
                        var open = i + 2;
                        while (open < end && At(open) != "{") open++;
                        if (!_ends.TryGetValue(open, out var close))
                        {
                            _owner.Error = "Missing class body for " + _owner._name;
                            return;
                        }
                        if (At(i + 2) == ":")
                        {
                            var bases = Join(i + 3, open).Split(',');
                            var baseName = bases[0].Split('.').Last();
                            if (baseName == "AUIComponent" || baseName == "AUIWindow")
                                _owner.UiBase = baseName;
                            if (bases.Any(b => b.Split('.').Last() is "INotifyPropertyChanged" or "AUIView"))
                                _owner.ImplementsNotifyPropertyChanged = true;
                        }
                        if (At(i) == "struct")
                            _owner.IsValueType = true;
                        _owner.BodyStart = _positions[open] + 1;
                        _owner.BodyEnd = _positions[close];
                        for (var m = open + 1; m < close;) m = ReadMember(m, close);
                        i = open;
                    }
                    else if (!_owner._requirePartialClass && (At(i) == "class" || At(i) == "struct") &&
                             _owner._name.IndexOf('.') >= 0)
                    {
                        var typeName = At(i + 1);
                        var open = i + 2;
                        while (open < end && At(open) != "{") open++;
                        if (open < end && _ends.TryGetValue(open, out var close))
                        {
                            if (ns == _owner._namespace && _owner._name.StartsWith(typeName + ".", StringComparison.Ordinal))
                                ReadNestedType(open + 1, close, _owner._name.Substring(typeName.Length + 1));
                            i = close;
                        }
                    }
                }
            }

            private void ReadNestedType(int start, int end, string remaining)
            {
                var dot = remaining.IndexOf('.');
                var target = dot >= 0 ? remaining.Substring(0, dot) : remaining;
                for (var i = start; i < end; i = Next(i))
                {
                    if ((At(i) == "class" || At(i) == "struct") && At(i + 1) == target)
                    {
                        var open = i + 2;
                        while (open < end && At(open) != "{") open++;
                        if (open >= end || !_ends.TryGetValue(open, out var close)) return;
                        if (dot >= 0)
                        {
                            ReadNestedType(open + 1, close, remaining.Substring(dot + 1));
                            return;
                        }
                        _found = true;
                        if (At(i + 2) == "<") _owner.Error = "Expected non-generic type " + _owner._name;
                        if (At(i) == "struct") _owner.IsValueType = true;
                        if (At(i + 2) == ":" &&
                            Join(i + 3, open).Split(',').Any(b => b.Split('.').Last() is "INotifyPropertyChanged" or "AUIView"))
                            _owner.ImplementsNotifyPropertyChanged = true;
                        _owner.BodyStart = _positions[open] + 1;
                        _owner.BodyEnd = _positions[close];
                        for (var m = open + 1; m < close;) m = ReadMember(m, close);
                        return;
                    }
                }
            }

            private string? ReadStringOrNameOfArg(int argStart, int argEnd)
            {
                if (argStart >= argEnd) return null;
                var arg = At(argStart);
                if (arg == "nameof" && At(argStart + 1) == "(")
                {
                    var close = Next(argStart + 1) - 1;
                    return close > argStart + 2 ? At(close - 1) : null;
                }
                if (arg.StartsWith("\"", StringComparison.Ordinal) && arg.EndsWith("\"", StringComparison.Ordinal) && arg.Length >= 2)
                    return UnquoteSimple(arg);
                return null;
            }

            private static string UnquoteSimple(string literal)
            {
                if (literal.StartsWith("@\"", StringComparison.Ordinal) && literal.Length >= 3)
                    return literal.Substring(2, literal.Length - 3).Replace("\"\"", "\"");
                if (literal.StartsWith("\"", StringComparison.Ordinal) && literal.Length >= 2)
                    return literal.Substring(1, literal.Length - 2).Replace("\\\"", "\"").Replace("\\\\", "\\");
                return literal;
            }

            private int ReadMember(int start, int end)
            {
                var i = start;
                var observable = false;
                var relay = false;
                string? relayCanExecute = null;
                var relayAllowConcurrent = false;
                var relayCancelOnClose = true;
                List<string>? notifyCommands = null;
                List<string>? notifyProperties = null;
                List<string>? bindings = null;
                List<BoundAttributeInfo>? boundAttrs = null;
                while (At(i) == "[")
                {
                    var after = Next(i);
                    for (var a = i + 1; a < after - 1; a = Next(a))
                    {
                        var rawAttr = At(a);
                        var attr = _aliases.TryGetValue(rawAttr, out var alias) ? alias : rawAttr;
                        if (At(a - 1) == ".")
                        {
                            var firstSegment = a;
                            while (At(firstSegment - 1) == ".") firstSegment -= 2;
                            attr = Join(firstSegment, a + 1);
                        }
                        const string prefix = "ObFramework.Plugins.UI.";
                        if (attr.StartsWith(prefix, StringComparison.Ordinal)) attr = attr.Substring(prefix.Length);
                        const string controlsPrefix = "ObFramework.Plugins.UI.Controls.";
                        if (attr.StartsWith(controlsPrefix, StringComparison.Ordinal)) attr = attr.Substring(controlsPrefix.Length);
                        var isObservableAttr = attr == "ObservableProperty" || attr == "ObservablePropertyAttribute";
                        var isRelayAttr = attr == "RelayCommand" || attr == "RelayCommandAttribute";
                        observable |= isObservableAttr;
                        relay |= isRelayAttr;
                        if (isRelayAttr && At(a + 1) == "(")
                        {
                            var argClose = Next(a + 1) - 1;
                            for (var p = a + 2; p < argClose; p = Next(p))
                            {
                                if (At(p + 1) != "=") continue;
                                var key = At(p);
                                var valStart = p + 2;
                                var valEnd = valStart;
                                while (valEnd < argClose && At(valEnd) != ",") valEnd = Next(valEnd);
                                if (key == "CanExecute")
                                    relayCanExecute = ReadStringOrNameOfArg(valStart, valEnd);
                                else if (key == "AllowConcurrentExecutions")
                                    relayAllowConcurrent = At(valStart) == "true";
                                else if (key == "CancelOnClose")
                                    relayCancelOnClose = At(valStart) != "false";
                                p = valEnd - 1;
                            }
                        }
                        else if ((attr == "NotifyCanExecuteChangedFor" || attr == "NotifyCanExecuteChangedForAttribute") && At(a + 1) == "(")
                        {
                            var target = ReadStringOrNameOfArg(a + 2, Next(a + 1) - 1);
                            if (!string.IsNullOrEmpty(target))
                                (notifyCommands ??= new List<string>()).Add(target!);
                        }
                        else if ((attr == "NotifyPropertyChangedFor" || attr == "NotifyPropertyChangedForAttribute") && At(a + 1) == "(")
                        {
                            var target = ReadStringOrNameOfArg(a + 2, Next(a + 1) - 1);
                            if (!string.IsNullOrEmpty(target))
                                (notifyProperties ??= new List<string>()).Add(target!);
                        }
                        else if (rawAttr.StartsWith("UIBind", StringComparison.Ordinal) && At(a + 1) == "(")
                        {
                            var argClose = Next(a + 1) - 1;
                            var source = ReadStringOrNameOfArg(a + 2, argClose) ?? string.Empty;
                            if (source.Length == 0) continue;
                            var isCommand = rawAttr.StartsWith("UIBindCommand", StringComparison.Ordinal);
                            var twoWay = false;
                            string? explicitTarget = null;
                            for (var p = a + 2; p < argClose; p = Next(p))
                            {
                                if (At(p + 1) != "=") continue;
                                if (At(p) == "Mode")
                                {
                                    var value = p + 2;
                                    while (At(value + 1) == "." || At(value + 1) == "::") value += 2;
                                    if (At(value) == "TwoWay")
                                    {
                                        twoWay = true;
                                        _owner.TwoWaySources.Add(source);
                                    }
                                }
                                else if (At(p) == "Target")
                                {
                                    var valEnd = p + 2;
                                    while (valEnd < argClose && At(valEnd) != ",") valEnd = Next(valEnd);
                                    explicitTarget = ReadStringOrNameOfArg(p + 2, valEnd);
                                    p = valEnd - 1;
                                }
                            }
                            (bindings ??= new List<string>()).Add(source);
                            (boundAttrs ??= new List<BoundAttributeInfo>()).Add(new BoundAttributeInfo
                            {
                                Source = source,
                                Target = explicitTarget,
                                IsCommand = isCommand,
                                TwoWay = twoWay,
                            });
                        }
                    }
                    i = after;
                }
                var mods = i;
                while (Modifiers.Contains(At(i))) i++;
                bool Has(string word) => _tokens.IndexOf(word, mods, i - mods) >= 0;
                var instance = !Has("static") && !Has("const");
                var publicOrInternal = Has("public") || Has("internal");
                var isPrivate = Has("private") && !Has("protected");
                var visible = instance && publicOrInternal && !Has("private");
                var first = i;
                var angle = 0;
                while (i < end)
                {
                    var token = At(i);
                    if (token == "<") angle++;
                    if (token == ">") angle--;
                    if (token == ";" || token == "{" || token == "=" || token == "=>" ||
                        token == "(" || token == ":" || token == "," && angle == 0) break;
                    i = Next(i);
                }
                if (i >= end || i <= first) return Next(i);
                if (At(i) == "(" && first + 1 == i && At(first) == _owner._name)
                {
                    i = Next(i);
                    while (i < end && At(i) != "{" && At(i) != ";") i = Next(i);
                    return Next(i);
                }
                var nameIndex = i - 1;
                var isGenericMethod = false;
                if (At(i) == "(" && At(nameIndex) == ">")
                {
                    var depth = 0;
                    for (var back = nameIndex; back >= first; back--)
                    {
                        if (At(back) == ">") depth++;
                        else if (At(back) == "<" && --depth == 0)
                        {
                            nameIndex = back - 1;
                            isGenericMethod = true;
                            break;
                        }
                    }
                }
                var name = At(nameIndex);
                if (_conditional.Contains(start) || _conditional.Contains(nameIndex))
                    _owner.Error = $"Cannot verify conditional declaration {_owner._name}.{name}";
                var type = Join(first, nameIndex);
                if (_aliases.TryGetValue(type, out var resolved)) type = resolved;
                var member = _owner.Reserve(name);
                if (bindings != null) _owner.Bindings[name] = bindings;
                if (boundAttrs != null) _owner.BoundAttributes[name] = boundAttrs;
                if (type == "ObFramework.Plugins.Godot.UI.AUIComponent" && At(i) == "=")
                    _owner.ComponentFields.Add(name);
                if (type == "class")
                {
                    var open = i;
                    while (open < end && At(open) != "{") open++;
                    var baseType = At(i) == ":" ? Join(i + 1, open).Split(',')[0] : "";
                    member.Command = true;
                    member.Readable = visible && !Has("abstract") &&
                        (baseType == "AUICommand" || baseType == "AUIAsyncCommand" ||
                         baseType == "ObFramework.Plugins.UI.AUICommand" || baseType == "ObFramework.Plugins.UI.AUIAsyncCommand")
                        && HasButtonConstructor(open, name);
                    return Next(open);
                }
                if (At(i) == "(")
                {
                    var after = Next(i);
                    var empty = after == i + 2;
                    var sig = ParseMethodSignature(name, type, i + 1, after - 1, Has("static"), isPrivate, publicOrInternal, isGenericMethod);
                    if (!_owner.Methods.TryGetValue(name, out var sigList))
                        _owner.Methods.Add(name, sigList = new List<MethodSignature>());
                    sigList.Add(sig);
                    if (type == "void" && instance && (empty || sig.ParameterTypes.Count == 1))
                    {
                        if (Has("partial") && At(after) != ";") _owner.Hooks.Add(name);
                        if (empty && name == "_Ready" && Has("override")) _owner.OverridesReady = true;
                    }
                    if (relay)
                    {
                        var command = _owner.Reserve((name.Length > 5 && name.EndsWith("Async", StringComparison.Ordinal)
                            ? name.Substring(0, name.Length - 5) : name) + "Command");
                        command.SourceName = name;
                        command.Command = true;
                        var isTask = type == "Task" || type == "ValueTask" ||
                            type == "System.Threading.Tasks.Task" || type == "System.Threading.Tasks.ValueTask";
                        command.IsAsync = isTask;
                        command.CanExecute = relayCanExecute;
                        command.AllowConcurrentExecutions = relayAllowConcurrent;
                        command.CancelOnClose = relayCancelOnClose;
                        if (instance && !isGenericMethod && !sig.HasUnsupportedModifier)
                        {
                            static bool IsCt(string p) => p == "CancellationToken" || p == "System.Threading.CancellationToken";
                            if (!isTask && type == "void")
                            {
                                if (sig.ParameterTypes.Count == 0)
                                    command.Readable = true;
                                else if (sig.ParameterTypes.Count == 1 && !IsCt(sig.ParameterTypes[0]))
                                {
                                    command.ParameterType = sig.ParameterTypes[0];
                                    command.Readable = true;
                                }
                            }
                            else if (isTask)
                            {
                                if (sig.ParameterTypes.Count == 0)
                                    command.Readable = true;
                                else if (sig.ParameterTypes.Count == 1)
                                {
                                    if (!IsCt(sig.ParameterTypes[0]))
                                        command.ParameterType = sig.ParameterTypes[0];
                                    command.Readable = true;
                                }
                                else if (sig.ParameterTypes.Count == 2 && !IsCt(sig.ParameterTypes[0]) && IsCt(sig.ParameterTypes[1]))
                                {
                                    command.ParameterType = sig.ParameterTypes[0];
                                    command.Readable = true;
                                }
                            }
                        }
                    }
                    i = after;
                    while (i < end && At(i) != ";" && At(i) != "{" && At(i) != "=>") i = Next(i);
                    if (At(i) == "{") return Next(i);
                }
                else if (At(i) == "{")
                {
                    bool Accessor(string keyword, out bool exprBodied)
                    {
                        exprBodied = false;
                        for (var j = i + 1; j < Next(i) - 1; j = Next(j))
                        {
                            if (_conditional.Contains(j)) _owner.Error = $"Cannot verify conditional accessor {_owner._name}.{name}";
                            if (At(j) == keyword && (At(j + 1) == ";" || At(j + 1) == "{" || At(j + 1) == "=>"))
                            {
                                exprBodied = At(j + 1) == "=>";
                                return At(j - 1) != "private" && At(j - 1) != "protected";
                            }
                        }
                        return false;
                    }
                    var canGet = Accessor("get", out var getExpr);
                    var canSet = Accessor("set", out _);
                    var obs = observable && getExpr && !canSet
                        ? ObservabilityKind.ComputedObservable
                        : ObservabilityKind.Unobservable;
                    Data(member, type, visible && canGet, canSet, obs);
                    i = Next(i);
                    if (At(i) != "=") return i;
                }
                else if (At(i) == "=>")
                {
                    var obs = observable ? ObservabilityKind.ComputedObservable : ObservabilityKind.Unobservable;
                    Data(member, type, visible, false, obs);
                }
                else
                {
                    while (true)
                    {
                        Data(member, type, visible, !Has("readonly"), ObservabilityKind.Unobservable);
                        if (observable && PropertyName(name) is string property)
                        {
                            var generated = _owner.Reserve(property);
                            generated.SourceName = name;
                            Data(generated, type, instance && !Has("readonly"), true, ObservabilityKind.Observable);
                            if (notifyCommands != null)
                            {
                                generated.NotifyCanExecuteChangedFor = new List<string>(notifyCommands);
                                foreach (var cmd in notifyCommands)
                                    RecordSource(_owner.NotifyCommandSources, cmd, property);
                            }
                            if (notifyProperties != null)
                            {
                                generated.NotifyPropertyChangedFor = new List<string>(notifyProperties);
                                foreach (var prop in notifyProperties)
                                    RecordSource(_owner.NotifyPropertySources, prop, property);
                            }
                        }
                        while (i < end && At(i) != ";" && At(i) != ",") i = Next(i);
                        if (At(i) != ",") break;
                        name = At(i + 1);
                        member = _owner.Reserve(name);
                        i += 2;
                    }
                }
                while (i < end && At(i) != ";") i = Next(i);
                return i + 1;
            }

            private MethodSignature ParseMethodSignature(string name, string rawReturnType, int start, int end,
                bool isStatic, bool isPrivate, bool publicOrInternal, bool isGeneric)
            {
                var sig = new MethodSignature
                {
                    Name = name,
                    ReturnType = NormalizeTypeName(rawReturnType),
                    IsStatic = isStatic,
                    IsPrivate = isPrivate,
                    IsPublicOrInternal = publicOrInternal,
                    IsGeneric = isGeneric,
                };
                var p = start;
                while (p < end)
                {
                    // Skip parameter attributes like [Optional]
                    while (p < end && At(p) == "[") p = Next(p);
                    var segEnd = p;
                    var depth = 0;
                    while (segEnd < end)
                    {
                        var tok = At(segEnd);
                        if (tok == "<") depth++;
                        else if (tok == ">") depth--;
                        else if (tok == "," && depth == 0) break;
                        segEnd = Next(segEnd);
                    }
                    if (segEnd > p)
                    {
                        var isOut = false;
                        while (p < segEnd && (At(p) == "out" || At(p) == "ref" || At(p) == "in" || At(p) == "params" || At(p) == "this"))
                        {
                            if (At(p) == "out") isOut = true;
                            else sig.HasUnsupportedModifier = true;
                            p++;
                        }
                        var eq = p;
                        while (eq < segEnd && At(eq) != "=") eq = Next(eq);
                        if (eq > p + 1)
                        {
                            var rawParam = Join(p, eq - 1);
                            if (_aliases.TryGetValue(rawParam, out var resolvedParam)) rawParam = resolvedParam;
                            sig.ParameterTypes.Add(NormalizeTypeName(rawParam));
                            sig.IsOut.Add(isOut);
                        }
                    }
                    p = segEnd + 1;
                }
                return sig;
            }

            private bool HasButtonConstructor(int open, string name)
            {
                var any = false;
                for (var i = open + 1; i < Next(open) - 1; i = Next(i))
                {
                    if (At(i) != name || At(i + 1) != "(" || At(i - 1) == "new") continue;
                    any = true;
                    if (At(i - 1) != "public") continue;
                    var after = Next(i + 1);
                    if (after == i + 3 || (after >= i + 5 && Join(i + 2, after - 2) == _owner._name)) return true;
                }
                return !any;
            }
        }
    }
}
