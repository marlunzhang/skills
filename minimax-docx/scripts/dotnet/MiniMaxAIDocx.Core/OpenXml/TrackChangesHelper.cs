using System.Globalization;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace MiniMaxAIDocx.Core.OpenXml;

/// <summary>
/// Helpers for Track Changes (revision marks) operations.
/// </summary>
public static class TrackChangesHelper
{
    private static readonly object s_revisionIdLock = new();
    private static long s_revisionCounter;

    /// <summary>
    /// Allocates a revision ID when no document context is available (for example, a detached run).
    /// Callers working with an existing document should prefer the overload that accepts the
    /// document, main part, or an attached element so existing revision IDs are scanned first.
    /// </summary>
    public static string AllocateRevisionId()
    {
        return AllocateRevisionId((MainDocumentPart?)null);
    }

    /// <summary>
    /// Allocates a revision ID, scanning the document containing <paramref name="context"/>
    /// when it is attached so existing revision IDs in the document are not reused.
    /// </summary>
    public static string AllocateRevisionId(OpenXmlElement context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return AllocateRevisionId(FindMainDocumentPart(context));
    }

    /// <summary>
    /// Allocates a revision ID, scanning <paramref name="document"/> for existing revision IDs.
    /// Use this overload when the target run/paragraph has not been attached to the document yet.
    /// </summary>
    public static string AllocateRevisionId(WordprocessingDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return AllocateRevisionId(document.MainDocumentPart);
    }

    /// <summary>
    /// Wraps a run in a w:ins element to propose an insertion.
    /// If the run is attached to a parent, it is replaced in-place by the InsertedRun.
    /// </summary>
    public static InsertedRun ProposeInsertion(Run run, string author, DateTime date)
    {
        return ProposeInsertion(run, author, date, FindMainDocumentPart(run));
    }

    /// <summary>
    /// Proposes an insertion for a run that may still be detached, using <paramref name="document"/>
    /// to allocate a revision ID that does not collide with existing revision marks.
    /// </summary>
    public static InsertedRun ProposeInsertion(Run run, string author, DateTime date, WordprocessingDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return ProposeInsertion(run, author, date, document.MainDocumentPart);
    }

    private static InsertedRun ProposeInsertion(Run run, string author, DateTime date, MainDocumentPart? mainPart)
    {
        var ins = new InsertedRun
        {
            Author = author,
            Date = date,
            Id = AllocateRevisionId(mainPart)
        };
        if (run.Parent != null)
        {
            run.InsertBeforeSelf(ins);
            run.Remove();
        }
        ins.Append(run);
        return ins;
    }

    /// <summary>
    /// Wraps a run in a w:del element, converting w:t to w:delText and w:instrText to w:delInstrText.
    /// If the run is attached to a parent, it is replaced in-place by the DeletedRun.
    /// </summary>
    public static DeletedRun ProposeDeletion(Run run, string author, DateTime date)
    {
        return ProposeDeletion(run, author, date, FindMainDocumentPart(run));
    }

    /// <summary>
    /// Proposes a deletion for a run that may still be detached, using <paramref name="document"/>
    /// to allocate a revision ID that does not collide with existing revision marks.
    /// </summary>
    public static DeletedRun ProposeDeletion(Run run, string author, DateTime date, WordprocessingDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return ProposeDeletion(run, author, date, document.MainDocumentPart);
    }

    private static DeletedRun ProposeDeletion(Run run, string author, DateTime date, MainDocumentPart? mainPart)
    {
        // Convert w:t elements to w:delText
        foreach (var text in run.Elements<Text>().ToList())
        {
            var delText = new DeletedText { Text = text.Text, Space = SpaceProcessingModeValues.Preserve };
            text.InsertAfterSelf(delText);
            text.Remove();
        }

        // Convert w:instrText elements to w:delInstrText
        foreach (var instr in run.Elements<FieldCode>().ToList())
        {
            var delInstr = new DeletedFieldCode { Text = instr.Text, Space = SpaceProcessingModeValues.Preserve };
            instr.InsertAfterSelf(delInstr);
            instr.Remove();
        }

        var del = new DeletedRun
        {
            Author = author,
            Date = date,
            Id = AllocateRevisionId(mainPart)
        };
        if (run.Parent != null)
        {
            run.InsertBeforeSelf(del);
            run.Remove();
        }
        del.Append(run);
        return del;
    }

    private static MainDocumentPart? FindMainDocumentPart(OpenXmlElement element)
    {
        var current = element;
        while (current != null)
        {
            if (current is Document doc && doc.MainDocumentPart != null)
                return doc.MainDocumentPart;
            current = current.Parent;
        }
        return null;
    }

    /// <summary>
    /// Accepts an insertion by removing the w:ins wrapper and keeping content.
    /// </summary>
    public static void AcceptInsertion(OpenXmlElement insElement)
    {
        if (insElement is not InsertedRun) return;
        var parent = insElement.Parent;
        if (parent == null) return;

        var children = insElement.ChildElements.ToList();
        foreach (var child in children)
        {
            child.Remove();
            insElement.InsertBeforeSelf(child);
        }
        insElement.Remove();
    }

    /// <summary>
    /// Accepts a deletion by removing a valid w:del element and its content.
    /// </summary>
    public static void AcceptDeletion(OpenXmlElement delElement)
    {
        if (delElement is not (DeletedRun or Deleted or DeletedMathControl)) return;
        if (delElement.Parent != null) delElement.Remove();
    }

    /// <summary>
    /// Finds the maximum existing revision ID across body, headers, and footers and returns the next one.
    /// </summary>
    public static int GetNextRevisionId(WordprocessingDocument doc)
    {
        var mainPart = doc.MainDocumentPart;
        if (mainPart == null) return 1;
        long next = GetMaxRevisionId(mainPart) + 1;
        return next > int.MaxValue ? int.MaxValue : (int)next;
    }

    private static string AllocateRevisionId(MainDocumentPart? mainPart)
    {
        lock (s_revisionIdLock)
        {
            long maxExisting = mainPart != null ? GetMaxRevisionId(mainPart) : 0;
            long baseId = Math.Max(maxExisting, s_revisionCounter);
            if (baseId >= long.MaxValue - 1)
                throw new InvalidOperationException("Revision ID counter exhausted.");
            long next = baseId + 1;
            s_revisionCounter = next;
            return next.ToString(CultureInfo.InvariantCulture);
        }
    }

    private static long GetMaxRevisionId(MainDocumentPart mainPart)
    {
        long maxId = 0;
        var roots = new List<OpenXmlElement>();
        if (mainPart.Document?.Body != null) roots.Add(mainPart.Document.Body);
        foreach (var hp in mainPart.HeaderParts) if (hp.Header != null) roots.Add(hp.Header);
        foreach (var fp in mainPart.FooterParts) if (fp.Footer != null) roots.Add(fp.Footer);
        if (mainPart.FootnotesPart?.Footnotes != null) roots.Add(mainPart.FootnotesPart.Footnotes);
        if (mainPart.EndnotesPart?.Endnotes != null) roots.Add(mainPart.EndnotesPart.Endnotes);
        if (mainPart.WordprocessingCommentsPart?.Comments != null) roots.Add(mainPart.WordprocessingCommentsPart.Comments);

        foreach (var root in roots)
        {
            foreach (var element in root.Descendants())
            {
                if (!IsRevisionElement(element)) continue;
                var idAttr = element.GetAttributes().FirstOrDefault(a => a.LocalName == "id");
                if (idAttr.Value != null
                    && long.TryParse(idAttr.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long id)
                    && id > maxId)
                    maxId = id;
            }
        }
        return maxId;
    }

    private static bool IsRevisionElement(OpenXmlElement el) =>
        el is InsertedRun or DeletedRun or Inserted or Deleted or CellInsertion or CellDeletion
            or CellMerge or MoveFromRun or MoveToRun or MoveFromRangeStart or MoveFromRangeEnd
            or MoveToRangeStart or MoveToRangeEnd
            or RunPropertiesChange or ParagraphPropertiesChange or TablePropertiesChange
            or TableRowPropertiesChange or TableCellPropertiesChange or SectionPropertiesChange
            or NumberingChange or CustomXmlInsRangeStart or CustomXmlDelRangeStart;
}
