#nullable enable
using System.Collections.Generic;
using System.Text;

namespace ObFramework.Editor.Core
{
    /// <summary>Emits static registrations for validated View and window pairs.</summary>
    public static class UIRegistryEmitter
    {
        /// <summary>Builds the registry source text (also used by tests to inspect exact emission).</summary>
        public static string BuildSource(
            string @namespace,
            string className,
            string methodName,
            string adapterTypeName,
            IReadOnlyList<UIRegistryResolvedEntry> registrations,
            string engineName,
            string menuPath)
        {
            var hasNamespace = !string.IsNullOrEmpty(@namespace);
            var classIndent = hasNamespace ? "    " : string.Empty;
            var memberIndent = classIndent + "    ";
            var bodyIndent = memberIndent + "    ";

            var builder = new StringBuilder();
            builder.AppendLine("// ------------------------------------------------------------------------------");
            builder.Append("// OBF UI 2.0 static UI registry generated from setup.json by the ").Append(engineName).AppendLine(" Editor tooling.");
            builder.Append("// Replaceable file: rerun ").Append(menuPath).AppendLine(" instead of editing it.");
            builder.AppendLine("// Registrations are explicit registry calls; the game runtime never reads setup.json.");
            builder.AppendLine("// ------------------------------------------------------------------------------");
            if (hasNamespace)
            {
                builder.Append("namespace ").Append(@namespace).AppendLine();
                builder.AppendLine("{");
            }

            builder.Append(classIndent).Append("/// <summary>Explicit ").Append(engineName).AppendLine(" View-to-window-to-resource registrations generated from setup.json.</summary>");
            builder.Append(classIndent).Append("public static class ").Append(className).AppendLine();
            builder.Append(classIndent).AppendLine("{");
            builder.Append(memberIndent).AppendLine("/// <summary>Registers every generated UI View with the UI plugin registry. Call once during application startup.</summary>");
            builder.Append(memberIndent).Append("public static void ").Append(methodName).Append("(global::")
                .Append(adapterTypeName).AppendLine(" adapter)");
            builder.Append(memberIndent).AppendLine("{");
            builder.Append(bodyIndent).AppendLine("if (adapter == null)");
            builder.Append(bodyIndent).Append("    throw new global::System.ArgumentNullException(").Append("nameof(adapter));");
            builder.AppendLine();
            builder.AppendLine();

            if (registrations.Count == 0)
            {
                builder.Append(bodyIndent).Append("// No generated View/window pairs were found; add them and rerun ").Append(menuPath).AppendLine(".");
            }
            else
            {
                for (var index = 0; index < registrations.Count; index++)
                {
                    var registration = registrations[index];
                    builder.Append(bodyIndent).Append("adapter.Register<global::").Append(registration.ViewTypeFullName)
                        .Append(", global::").Append(registration.WindowTypeFullName).Append(">(")
                        .Append(EditorNaming.ToCSharpStringLiteral(registration.ResourceKey)).Append(')');
                    builder.AppendLine(";");
                }
            }

            builder.Append(memberIndent).AppendLine("}");
            builder.Append(classIndent).AppendLine("}");
            if (hasNamespace)
                builder.AppendLine("}");
            return builder.ToString();
        }
    }
}
