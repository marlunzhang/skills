using System.Text;
using System.Xml.Linq;

namespace MiniMaxAIDocx.Core.OpenXml;

/// <summary>
/// Result of a run merge operation.
/// </summary>
public record RunMergeResult(int OriginalRunCount, int MergedRunCount, int SizeReductionBytes);

/// <summary>
/// Merges strictly adjacent w:r elements with identical w:rPr formatting to reduce document size
/// without crossing hyperlinks, bookmarks, comments, tracked changes, or non-text runs.
/// </summary>
public static class RunMerger
{
    /// <summary>
    /// Merges adjacent runs with identical formatting in all paragraphs of the document.
    /// </summary>
    public static RunMergeResult MergeRuns(XDocument document)
    {
        var root = document.Root;
        if (root == null) return new(0, 0, 0);

        int beforeBytes = Encoding.UTF8.GetByteCount(document.ToString(SaveOptions.DisableFormatting));
        int originalCount = 0;
        int removedCount = 0;

        foreach (var container in root.Descendants(Ns.W + "p").Concat(root.Descendants(Ns.W + "hyperlink")))
        {
            var children = container.Elements().ToList();
            originalCount += children.Count(e => e.Name == Ns.W + "r");

            // Walk right-to-left over ALL direct child elements so only strictly adjacent runs merge.
            for (int i = children.Count - 1; i > 0; i--)
            {
                var current = children[i];
                var previous = children[i - 1];

                if (current.Name != Ns.W + "r" || previous.Name != Ns.W + "r")
                    continue;

                if (!AreRunPropertiesEqual(previous, current)) continue;

                // Only merge runs that contain strictly w:t (plus optional w:rPr) so
                // drawings, breaks, tabs, fields, and footnotes are never lost.
                var curChildren = current.Elements().Where(e => e.Name != Ns.W + "rPr").ToList();
                var prevChildren = previous.Elements().Where(e => e.Name != Ns.W + "rPr").ToList();
                if (curChildren.Count == 0 || prevChildren.Count == 0) continue;
                if (!curChildren.All(e => e.Name == Ns.W + "t") || !prevChildren.All(e => e.Name == Ns.W + "t"))
                    continue;

                var prevText = previous.Elements(Ns.W + "t").LastOrDefault();
                var currText = current.Elements(Ns.W + "t").FirstOrDefault();
                if (currText != null && prevText != null)
                {
                    bool preserveSpace =
                        prevText.Attribute(XNamespace.Xml + "space")?.Value == "preserve" ||
                        currText.Attribute(XNamespace.Xml + "space")?.Value == "preserve";

                    prevText.Value += currText.Value;
                    if (preserveSpace || NeedsSpacePreserve(prevText.Value))
                    {
                        prevText.SetAttributeValue(XNamespace.Xml + "space", "preserve");
                    }

                    foreach (var extra in current.Elements(Ns.W + "t").Skip(1))
                        previous.Add(new XElement(extra));

                    current.Remove();
                    children.RemoveAt(i);
                    removedCount++;
                }
            }
        }

        int afterBytes = Encoding.UTF8.GetByteCount(document.ToString(SaveOptions.DisableFormatting));
        return new(originalCount, originalCount - removedCount, Math.Max(0, beforeBytes - afterBytes));
    }

    private static bool NeedsSpacePreserve(string text)
    {
        return text.Length > 0 && (char.IsWhiteSpace(text[0]) || char.IsWhiteSpace(text[^1]));
    }

    private static bool AreRunPropertiesEqual(XElement run1, XElement run2)
    {
        var rPr1 = run1.Element(Ns.W + "rPr");
        var rPr2 = run2.Element(Ns.W + "rPr");

        bool empty1 = rPr1 == null || (!rPr1.HasElements && !rPr1.HasAttributes);
        bool empty2 = rPr2 == null || (!rPr2.HasElements && !rPr2.HasAttributes);
        if (empty1 && empty2) return true;
        if (empty1 || empty2) return false;

        return XNode.DeepEquals(rPr1, rPr2);
    }
}
