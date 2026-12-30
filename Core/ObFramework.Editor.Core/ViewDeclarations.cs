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
        internal sealed class Member
        {
            public string Type = string.Empty;
            public bool Readable;
            public bool Writable;
            public bool Command;
            public string SourceName = string.Empty;

            public bool Matches(string? type, bool twoWay) =>
                Readable && (type == null ? Command : !Command && Type == type && (!twoWay || Writable));
        }

        private readonly string _namespace;
        private readonly string _name;
        private readonly string? _contract;
        public readonly Dictionary<string, Member> Members = new Dictionary<string, Member>(StringComparer.Ordinal);
        public readonly HashSet<string> Hooks = new HashSet<string>(StringComparer.Ordinal);
        public readonly Dictionary<string, List<string>> Bindings = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        public readonly HashSet<string> ComponentFields = new HashSet<string>(StringComparer.Ordinal);
        public readonly HashSet<string> TwoWaySources = new HashSet<string>(StringComparer.Ordinal);
        public string? UiBase { get; private set; }
        public bool NonPartialContract { get; private set; }
        public bool HasContract { get; private set; }
        public bool OverridesReady { get; private set; }
        public string? Error { get; private set; }
        public int BodyStart { get; private set; }
        public int BodyEnd { get; private set; }

        public ViewDeclarations(string ns, string name, string? contract = null)
        {
            _namespace = ns;
            _name = name;
            _contract = contract;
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
                    if (names.Any(name => source.IndexOf(name, StringComparison.Ordinal) >= 0))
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

        private static void Data(Member member, string type, bool readable, bool writable)
        {
            var angle = type.IndexOf('<');
            if (angle > 0 && type.TrimEnd('?').EndsWith(">", StringComparison.Ordinal))
            {
                var wrapper = type.Substring(0, angle);
                if (wrapper.StartsWith("ObFramework.Core.", StringComparison.Ordinal))
                    wrapper = wrapper.Substring("ObFramework.Core.".Length);
                if (wrapper == "BindableProperty" || wrapper == "IBindableProperty" || wrapper == "IReadonlyBindableProperty")
                {
                    type = type.Substring(angle + 1, type.LastIndexOf('>') - angle - 1);
                    writable = wrapper != "IReadonlyBindableProperty";
                }
            }
            member.Type = type switch
            {
                "String" or "System.String" or "string?" or "String?" or "System.String?" => "string",
                "Int32" or "System.Int32" => "int",
                "Int64" or "System.Int64" => "long",
                "Boolean" or "System.Boolean" => "bool",
                "Single" or "System.Single" => "float",
                "Double" or "System.Double" => "double",
                _ => type
            };
            member.Readable = readable;
            member.Writable = writable;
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
                        if (At(i) != "class" || At(i - 1) != "partial" || At(i + 2) == "<")
                            _owner.Error = "Expected partial class " + _owner._name;
                        var open = i + 2;
                        while (open < end && At(open) != "{") open++;
                        if (!_ends.TryGetValue(open, out var close))
                        {
                            _owner.Error = "Missing class body for " + _owner._name;
                            return;
                        }
                        if (At(i + 2) == ":")
                        {
                            var baseName = Join(i + 3, open).Split(',')[0].Split('.').Last();
                            if (baseName == "AUIComponent" || baseName == "AUIWindow")
                                _owner.UiBase = baseName;
                        }
                        _owner.BodyStart = _positions[open] + 1;
                        _owner.BodyEnd = _positions[close];
                        for (var m = open + 1; m < close;) m = ReadMember(m, close);
                        i = open;
                    }
                }
            }

            private int ReadMember(int start, int end)
            {
                var i = start;
                var observable = false;
                var relay = false;
                List<string>? bindings = null;
                while (At(i) == "[")
                {
                    var after = Next(i);
                    for (var a = i + 1; a < after - 1; a = Next(a))
                    {
                        var attr = _aliases.TryGetValue(At(a), out var alias) ? alias : At(a);
                        if (At(a - 1) == ".")
                        {
                            var firstSegment = a;
                            while (At(firstSegment - 1) == ".") firstSegment -= 2;
                            attr = Join(firstSegment, a + 1);
                        }
                        const string prefix = "ObFramework.Plugins.UI.";
                        if (attr.StartsWith(prefix, StringComparison.Ordinal)) attr = attr.Substring(prefix.Length);
                        observable |= attr == "ObservableProperty" || attr == "ObservablePropertyAttribute";
                        relay |= attr == "RelayCommand" || attr == "RelayCommandAttribute";
                        if (At(a).StartsWith("UIBind", StringComparison.Ordinal) && At(a + 1) == "(")
                        {
                            var arg = At(a + 2);
                            var source = arg == "nameof" ? At(Next(a + 3) - 2) :
                                arg.StartsWith("\"", StringComparison.Ordinal) ? arg.Trim('"') : "";
                            if (source.Length == 0) continue;
                            (bindings ??= new List<string>()).Add(source);
                            for (var p = a + 2; p < Next(a + 1) - 1; p = Next(p))
                            {
                                if (At(p) == "Mode" && At(p + 1) == "=")
                                {
                                    var value = p + 2;
                                    while (At(value + 1) == "." || At(value + 1) == "::") value += 2;
                                    if (At(value) == "TwoWay") _owner.TwoWaySources.Add(source);
                                }
                            }
                        }
                    }
                    i = after;
                }
                var mods = i;
                while (Modifiers.Contains(At(i))) i++;
                bool Has(string word) => _tokens.IndexOf(word, mods, i - mods) >= 0;
                var instance = !Has("static") && !Has("const");
                var visible = instance && (Has("public") || Has("internal")) && !Has("private");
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
                var name = At(i - 1);
                if (_conditional.Contains(start) || _conditional.Contains(i - 1))
                    _owner.Error = $"Cannot verify conditional declaration {_owner._name}.{name}";
                var type = Join(first, i - 1);
                if (_aliases.TryGetValue(type, out var resolved)) type = resolved;
                var member = _owner.Reserve(name);
                if (bindings != null) _owner.Bindings[name] = bindings;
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
                    if (type == "void" && empty && instance)
                    {
                        if (Has("partial") && At(after) != ";") _owner.Hooks.Add(name);
                        if (name == "_Ready" && Has("override")) _owner.OverridesReady = true;
                    }
                    if (relay)
                    {
                        var command = _owner.Reserve((name.Length > 5 && name.EndsWith("Async", StringComparison.Ordinal)
                            ? name.Substring(0, name.Length - 5) : name) + "Command");
                        command.SourceName = name;
                        command.Command = true;
                        var task = type == "Task" || type == "ValueTask" || type == "System.Threading.Tasks.Task" || type == "System.Threading.Tasks.ValueTask";
                        var param = empty || after < i + 4 ? "" : Join(i + 1, after - 2);
                        command.Readable = instance && (type == "void" && empty || task &&
                            (empty || param == "CancellationToken" || param == "System.Threading.CancellationToken"));
                    }
                    i = after;
                    while (i < end && At(i) != ";" && At(i) != "{" && At(i) != "=>") i = Next(i);
                    if (At(i) == "{") return Next(i);
                }
                else if (At(i) == "{")
                {
                    bool Accessor(string keyword)
                    {
                        for (var j = i + 1; j < Next(i) - 1; j = Next(j))
                        {
                            if (_conditional.Contains(j)) _owner.Error = $"Cannot verify conditional accessor {_owner._name}.{name}";
                            if (At(j) == keyword && (At(j + 1) == ";" || At(j + 1) == "{" || At(j + 1) == "=>"))
                                return At(j - 1) != "private" && At(j - 1) != "protected";
                        }
                        return false;
                    }
                    Data(member, type, visible && Accessor("get"), Accessor("set"));
                    i = Next(i);
                    if (At(i) != "=") return i;
                }
                else if (At(i) == "=>") Data(member, type, visible, false);
                else
                {
                    while (true)
                    {
                        Data(member, type, visible, !Has("readonly"));
                        if (observable && PropertyName(name) is string property)
                        {
                            var generated = _owner.Reserve(property);
                            generated.SourceName = name;
                            Data(generated, type, instance && !Has("readonly"), true);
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
