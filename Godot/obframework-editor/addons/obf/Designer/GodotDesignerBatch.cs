#if TOOLS
#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using ObFramework.Editor.Core;

namespace ObFramework.GodotEditor.Designer
{
    internal static class GodotDesignerBatch
    {
        // The caller owns the preview. An explicit path always wins, including a previous edit
        // in this preview. Leave field collisions visible until the author disambiguates them.
        public static GodotDesignerConfig Preview(GodotDesignerConfig current,
            IEnumerable<GodotDesignerSceneNodeInfo> nodes, IReadOnlyDictionary<string, ViewDeclarations.Member> members)
        {
            var draft = GodotDesignerMetadataCodec.Clone(current);
            var paths = new HashSet<string>(current.Bindings.Select(b => b.NodePath), StringComparer.Ordinal);
            var known = current.Bindings.Where(b => b.Kind == GodotDesignerBindingKind.Data)
                .GroupBy(b => b.MemberName).ToDictionary(g => g.Key, g => g.First().DataType);
            foreach (var node in nodes)
            {
                if (!paths.Add(node.NodePath) || !GodotDesignerControlCatalog.TryGet(node.ControlType, out var spec))
                    continue;
                var name = node.NodePath.Split('/').Last();
                var entry = GodotDesignerControlCatalog.CreateDefaultEntry(node.NodePath, name, node.ControlType);
                draft.Bindings.Add(entry);
                if (entry.Kind == GodotDesignerBindingKind.Component) continue;

                // Prefer the exact name, then a conventional short name such as CountLabel → Count.
                var stem = EditorNaming.DefaultViewMemberName(name);
                foreach (var suffix in new[] { node.ControlType, "Slider", "Input", "Label", "Button", "Btn" })
                {
                    if (stem.Length <= suffix.Length || !stem.EndsWith(suffix, StringComparison.Ordinal)) continue;
                    stem = stem.Substring(0, stem.Length - suffix.Length);
                    break;
                }
                if (!members.ContainsKey(entry.MemberName) && !known.ContainsKey(entry.MemberName))
                {
                    var shortName = spec.SupportsCommand ? EditorNaming.DefaultCommandName(stem) : stem;
                    if (members.ContainsKey(shortName) || known.ContainsKey(shortName))
                        entry.MemberName = shortName;
                }
                if (!spec.SupportsData) continue;
                if (members.TryGetValue(entry.MemberName, out var member) && !member.Command)
                {
                    if (GodotDesignerControlCatalog.IsSupportedDataType(member.Type))
                        entry.DataType = member.Type;
                    if (!member.Writable) entry.Mode = GodotDesignerBindMode.OneWay;
                }
                else if (known.TryGetValue(entry.MemberName, out var type))
                    entry.DataType = type;
            }
            return draft;
        }

        public static string ReferenceKey(GodotDesignerBindingEntry entry)
        {
            if (entry.Kind == GodotDesignerBindingKind.Component) return "/" + entry.NodePath;
            if (entry.Kind == GodotDesignerBindingKind.Command &&
                GodotDesignerCdeRules.TryResolveCommandNames(entry.MemberName.Trim(), out _, out var command))
                return command;
            return entry.MemberName.Trim();
        }
    }
}
#endif
