using System.Security.Cryptography;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Office2013.Word;
using DocumentFormat.OpenXml.Office2019.Word.Cid;
using DocumentFormat.OpenXml.Office2021.Word.CommentsExt;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace MiniMaxAIDocx.Core.OpenXml;

/// <summary>
/// Manages modern Word comment parts across:
///   - word/comments.xml           (WordprocessingCommentsPart)
///   - word/commentsExtended.xml   (WordprocessingCommentsExPart)
///   - word/commentsIds.xml        (WordprocessingCommentsIdsPart)
///   - word/commentsExtensible.xml (WordCommentsExtensiblePart)
///   - word/people.xml             (WordprocessingPeoplePart, author identities)
/// plus paragraph/bookmark-anchored markers in word/document.xml.
/// </summary>
public static class CommentSynchronizer
{
    private const string DefaultTextId = "77777777";

    /// <summary>
    /// Adds a comment synchronized across all 4 comment XML parts and anchors it
    /// to the specified bookmark in document.xml (or to the last body paragraph
    /// when rangeBookmark is null/empty or not found).
    /// </summary>
    public static int AddComment(WordprocessingDocument doc, string text, string author, string? rangeBookmark = null)
    {
        var mainPart = doc.MainDocumentPart
            ?? throw new InvalidOperationException("Document has no main part.");

        var body = mainPart.Document?.Body
            ?? throw new InvalidOperationException("Document has no body.");

        var commentsPart = EnsureCommentsPart(mainPart);
        var commentsExPart = EnsureCommentsExPart(mainPart);
        var commentsIdsPart = EnsureCommentsIdsPart(mainPart);
        var commentsExtPart = EnsureCommentsExtensiblePart(mainPart);

        var nowUtc = DateTime.UtcNow;
        var commentId = GetNextCommentId(doc);
        var paraId = GenerateUniqueHexId(CollectExistingParaIds(commentsPart, commentsExPart, commentsIdsPart));
        var durableId = GenerateUniqueHexId(CollectExistingDurableIds(commentsIdsPart, commentsExtPart));

        var comment = BuildCommentElement(commentId, paraId, text, author, nowUtc);
        commentsPart.Comments!.Append(comment);

        commentsExPart.CommentsEx!.Append(new CommentEx
        {
            ParaId = paraId,
            Done = false
        });

        commentsIdsPart.CommentsIds!.Append(new CommentId
        {
            ParaId = paraId,
            DurableId = durableId
        });

        commentsExtPart.CommentsExtensible!.Append(new CommentExtensible
        {
            DurableId = durableId,
            DateUtc = nowUtc
        });

        AnchorCommentInBody(body, commentId.ToString(), rangeBookmark);

        EnsurePersonEntry(mainPart, author);
        SaveAllCommentParts(commentsPart, commentsExPart, commentsIdsPart, commentsExtPart);
        mainPart.Document?.Save();

        return commentId;
    }

    /// <summary>
    /// Adds a threaded reply linked to parentCommentId via w15:paraIdParent in commentsExtended.xml
    /// and synchronized across comments.xml, commentsIds.xml, and commentsExtensible.xml.
    /// Replies do not add separate range markers in document.xml.
    /// </summary>
    public static int AddReply(WordprocessingDocument doc, int parentCommentId, string text, string author)
    {
        var mainPart = doc.MainDocumentPart
            ?? throw new InvalidOperationException("Document has no main part.");

        var commentsPart = mainPart.WordprocessingCommentsPart
            ?? throw new InvalidOperationException("Document has no comments part.");

        var parentComment = commentsPart.Comments?.Elements<Comment>()
            .FirstOrDefault(c => c.Id?.Value == parentCommentId.ToString())
            ?? throw new InvalidOperationException($"Parent comment with id '{parentCommentId}' not found.");

        var commentsExPart = EnsureCommentsExPart(mainPart);
        var commentsIdsPart = EnsureCommentsIdsPart(mainPart);
        var commentsExtPart = EnsureCommentsExtensiblePart(mainPart);

        var existingParaIds = CollectExistingParaIds(commentsPart, commentsExPart, commentsIdsPart);
        var existingDurableIds = CollectExistingDurableIds(commentsIdsPart, commentsExtPart);

        var parentParaId = EnsureCommentTrackingEntry(
            parentComment, commentsExPart, commentsIdsPart, commentsExtPart,
            existingParaIds, existingDurableIds);

        var nowUtc = DateTime.UtcNow;
        var replyId = GetNextCommentId(doc);
        var replyParaId = GenerateUniqueHexId(existingParaIds);
        var replyDurableId = GenerateUniqueHexId(existingDurableIds);

        var reply = BuildCommentElement(replyId, replyParaId, text, author, nowUtc);
        commentsPart.Comments!.Append(reply);

        commentsExPart.CommentsEx!.Append(new CommentEx
        {
            ParaId = replyParaId,
            ParaIdParent = parentParaId,
            Done = false
        });

        commentsIdsPart.CommentsIds!.Append(new CommentId
        {
            ParaId = replyParaId,
            DurableId = replyDurableId
        });

        commentsExtPart.CommentsExtensible!.Append(new CommentExtensible
        {
            DurableId = replyDurableId,
            DateUtc = nowUtc
        });

        EnsurePersonEntry(mainPart, parentComment.Author?.Value);
        EnsurePersonEntry(mainPart, author);
        SaveAllCommentParts(commentsPart, commentsExPart, commentsIdsPart, commentsExtPart);

        return replyId;
    }

    /// <summary>
    /// Marks the specified comment as resolved (w15:done="1") in commentsExtended.xml
    /// by matching the comment's w14:paraId. Returns true if the comment was found and updated.
    /// </summary>
    public static bool ResolveComment(WordprocessingDocument doc, int commentId)
    {
        return SetCommentResolved(doc, commentId, resolved: true);
    }

    /// <summary>
    /// Reopens a previously resolved comment (w15:done="0") in commentsExtended.xml.
    /// </summary>
    public static bool ReopenComment(WordprocessingDocument doc, int commentId)
    {
        return SetCommentResolved(doc, commentId, resolved: false);
    }

    private static bool SetCommentResolved(WordprocessingDocument doc, int commentId, bool resolved)
    {
        var mainPart = doc.MainDocumentPart;
        var commentsPart = mainPart?.WordprocessingCommentsPart;
        if (mainPart == null || commentsPart?.Comments == null) return false;

        var comment = commentsPart.Comments.Elements<Comment>()
            .FirstOrDefault(c => c.Id?.Value == commentId.ToString());
        if (comment == null) return false;

        var commentsExPart = EnsureCommentsExPart(mainPart);
        var commentsIdsPart = EnsureCommentsIdsPart(mainPart);
        var commentsExtPart = EnsureCommentsExtensiblePart(mainPart);

        var existingParaIds = CollectExistingParaIds(commentsPart, commentsExPart, commentsIdsPart);
        var existingDurableIds = CollectExistingDurableIds(commentsIdsPart, commentsExtPart);

        var paraId = EnsureCommentTrackingEntry(
            comment, commentsExPart, commentsIdsPart, commentsExtPart,
            existingParaIds, existingDurableIds);

        var entry = commentsExPart.CommentsEx!.Elements<CommentEx>()
            .FirstOrDefault(e => string.Equals(e.ParaId?.Value, paraId, StringComparison.OrdinalIgnoreCase));

        if (entry != null)
        {
            entry.Done = resolved;
        }
        else
        {
            commentsExPart.CommentsEx.Append(new CommentEx
            {
                ParaId = paraId,
                Done = resolved
            });
        }

        SaveAllCommentParts(commentsPart, commentsExPart, commentsIdsPart, commentsExtPart);
        return true;
    }

    /// <summary>
    /// Finds the maximum existing comment ID and returns the next one.
    /// </summary>
    public static int GetNextCommentId(WordprocessingDocument doc)
    {
        var commentsPart = doc.MainDocumentPart?.WordprocessingCommentsPart;
        if (commentsPart?.Comments == null) return 1;

        int maxId = 0;
        foreach (var comment in commentsPart.Comments.Elements<Comment>())
        {
            if (comment.Id?.Value != null && int.TryParse(comment.Id.Value, out int id) && id > maxId)
                maxId = id;
        }
        return maxId + 1;
    }

    private static Comment BuildCommentElement(int commentId, string paraId, string text, string author, DateTime dateUtc)
    {
        var safeAuthor = author ?? "";
        var initials = safeAuthor.Length > 0 ? safeAuthor[..1].ToUpperInvariant() : "A";

        var commentPara = new Paragraph(
            new ParagraphProperties(new ParagraphStyleId { Val = "CommentText" }),
            new Run(
                new RunProperties(new RunStyle { Val = "CommentReference" }),
                new AnnotationReferenceMark()),
            new Run(new Text(text) { Space = SpaceProcessingModeValues.Preserve }))
        {
            ParagraphId = paraId,
            TextId = DefaultTextId
        };

        return new Comment(commentPara)
        {
            Id = commentId.ToString(),
            Author = safeAuthor,
            Date = dateUtc,
            Initials = initials
        };
    }

    private static void AnchorCommentInBody(Body body, string commentId, string? rangeBookmark)
    {
        var rangeStart = new CommentRangeStart { Id = commentId };
        var rangeEnd = new CommentRangeEnd { Id = commentId };
        var referenceRun = new Run(
            new RunProperties(new RunStyle { Val = "CommentReference" }),
            new CommentReference { Id = commentId });

        if (!string.IsNullOrEmpty(rangeBookmark))
        {
            var bookmarkStart = body.Descendants<BookmarkStart>()
                .FirstOrDefault(b => string.Equals(b.Name?.Value, rangeBookmark, StringComparison.Ordinal));
            if (bookmarkStart?.Id?.Value != null)
            {
                var bookmarkEnd = body.Descendants<BookmarkEnd>()
                    .FirstOrDefault(b => b.Id?.Value == bookmarkStart.Id.Value);

                if (bookmarkEnd != null)
                {
                    bookmarkStart.InsertAfterSelf(rangeStart);
                    bookmarkEnd.InsertBeforeSelf(rangeEnd);
                    if (bookmarkEnd.Parent is Paragraph)
                    {
                        bookmarkEnd.InsertBeforeSelf(referenceRun);
                    }
                    else
                    {
                        var refPara = bookmarkEnd.ElementsBefore().OfType<Paragraph>().LastOrDefault()
                            ?? bookmarkEnd.ElementsAfter().OfType<Paragraph>().FirstOrDefault()
                            ?? bookmarkEnd.Ancestors<Paragraph>().FirstOrDefault()
                            ?? body.Elements<Paragraph>().LastOrDefault()
                            ?? InsertParagraphBeforeSectPr(body);
                        refPara.Append(referenceRun);
                    }
                    return;
                }
            }
        }

        // Fallback: anchor around the last body paragraph's content (keeping pPr first).
        var targetPara = body.Elements<Paragraph>().LastOrDefault() ?? InsertParagraphBeforeSectPr(body);
        var pPr = targetPara.GetFirstChild<ParagraphProperties>();
        if (pPr != null)
            pPr.InsertAfterSelf(rangeStart);
        else
            targetPara.PrependChild(rangeStart);

        targetPara.Append(rangeEnd);
        targetPara.Append(referenceRun);
    }

    private static Paragraph InsertParagraphBeforeSectPr(Body body)
    {
        var para = new Paragraph();
        var sectPr = body.Elements<SectionProperties>().LastOrDefault();
        if (sectPr != null)
            sectPr.InsertBeforeSelf(para);
        else
            body.Append(para);
        return para;
    }

    private static string EnsureCommentTrackingEntry(
        Comment comment,
        WordprocessingCommentsExPart commentsExPart,
        WordprocessingCommentsIdsPart commentsIdsPart,
        WordCommentsExtensiblePart commentsExtPart,
        HashSet<string> existingParaIds,
        HashSet<string> existingDurableIds)
    {
        var lastPara = comment.Elements<Paragraph>().LastOrDefault();
        if (lastPara == null)
        {
            lastPara = new Paragraph();
            comment.Append(lastPara);
        }

        var paraId = lastPara.ParagraphId?.Value;
        if (string.IsNullOrEmpty(paraId))
        {
            paraId = GenerateUniqueHexId(existingParaIds);
            lastPara.ParagraphId = paraId;
            lastPara.TextId ??= DefaultTextId;
        }
        else
        {
            existingParaIds.Add(paraId.ToUpperInvariant());
        }

        var commentEx = commentsExPart.CommentsEx!.Elements<CommentEx>()
            .FirstOrDefault(e => string.Equals(e.ParaId?.Value, paraId, StringComparison.OrdinalIgnoreCase));
        if (commentEx == null)
        {
            commentsExPart.CommentsEx.Append(new CommentEx
            {
                ParaId = paraId,
                Done = false
            });
        }

        var commentIdEntry = commentsIdsPart.CommentsIds!.Elements<CommentId>()
            .FirstOrDefault(e => string.Equals(e.ParaId?.Value, paraId, StringComparison.OrdinalIgnoreCase));
        string? durableId;
        if (commentIdEntry == null)
        {
            durableId = GenerateUniqueHexId(existingDurableIds);
            commentsIdsPart.CommentsIds.Append(new CommentId
            {
                ParaId = paraId,
                DurableId = durableId
            });
        }
        else
        {
            durableId = commentIdEntry.DurableId?.Value;
            if (string.IsNullOrEmpty(durableId))
            {
                durableId = GenerateUniqueHexId(existingDurableIds);
                commentIdEntry.DurableId = durableId;
            }
        }

        var extEntry = commentsExtPart.CommentsExtensible!.Elements<CommentExtensible>()
            .FirstOrDefault(e => string.Equals(e.DurableId?.Value, durableId, StringComparison.OrdinalIgnoreCase));
        if (extEntry == null)
        {
            commentsExtPart.CommentsExtensible.Append(new CommentExtensible
            {
                DurableId = durableId,
                DateUtc = comment.Date?.HasValue == true ? comment.Date.Value.ToUniversalTime() : DateTime.UtcNow
            });
        }

        return paraId;
    }

    private static WordprocessingCommentsPart EnsureCommentsPart(MainDocumentPart mainPart)
    {
        var part = mainPart.WordprocessingCommentsPart ?? mainPart.AddNewPart<WordprocessingCommentsPart>();
        part.Comments ??= new Comments();
        return part;
    }

    private static WordprocessingCommentsExPart EnsureCommentsExPart(MainDocumentPart mainPart)
    {
        var part = mainPart.WordprocessingCommentsExPart ?? mainPart.AddNewPart<WordprocessingCommentsExPart>();
        part.CommentsEx ??= new CommentsEx();
        return part;
    }

    private static WordprocessingCommentsIdsPart EnsureCommentsIdsPart(MainDocumentPart mainPart)
    {
        var part = mainPart.WordprocessingCommentsIdsPart ?? mainPart.AddNewPart<WordprocessingCommentsIdsPart>();
        part.CommentsIds ??= new CommentsIds();
        return part;
    }

    private static WordCommentsExtensiblePart EnsureCommentsExtensiblePart(MainDocumentPart mainPart)
    {
        var part = mainPart.WordCommentsExtensiblePart ?? mainPart.AddNewPart<WordCommentsExtensiblePart>();
        part.CommentsExtensible ??= new CommentsExtensible();
        return part;
    }

    private static void EnsurePersonEntry(MainDocumentPart mainPart, string? author)
    {
        var safeAuthor = author ?? string.Empty;
        if (safeAuthor.Length == 0) return;

        var peoplePart = mainPart.WordprocessingPeoplePart ?? mainPart.AddNewPart<WordprocessingPeoplePart>();
        peoplePart.People ??= new People();

        if (!peoplePart.People.Elements<Person>().Any(p => p.Author?.Value == safeAuthor))
        {
            var person = new Person { Author = safeAuthor };
            person.Append(new PresenceInfo
            {
                ProviderId = "None",
                UserId = safeAuthor
            });
            peoplePart.People.Append(person);
        }
        peoplePart.People.Save();
    }

    private static HashSet<string> CollectExistingParaIds(
        WordprocessingCommentsPart commentsPart,
        WordprocessingCommentsExPart commentsExPart,
        WordprocessingCommentsIdsPart commentsIdsPart)
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (commentsPart.Comments != null)
        {
            foreach (var p in commentsPart.Comments.Descendants<Paragraph>())
                if (!string.IsNullOrEmpty(p.ParagraphId?.Value))
                    ids.Add(p.ParagraphId.Value);
        }
        if (commentsExPart.CommentsEx != null)
        {
            foreach (var c in commentsExPart.CommentsEx.Elements<CommentEx>())
            {
                if (!string.IsNullOrEmpty(c.ParaId?.Value)) ids.Add(c.ParaId.Value);
                if (!string.IsNullOrEmpty(c.ParaIdParent?.Value)) ids.Add(c.ParaIdParent.Value);
            }
        }
        if (commentsIdsPart.CommentsIds != null)
        {
            foreach (var c in commentsIdsPart.CommentsIds.Elements<CommentId>())
                if (!string.IsNullOrEmpty(c.ParaId?.Value)) ids.Add(c.ParaId.Value);
        }
        return ids;
    }

    private static HashSet<string> CollectExistingDurableIds(
        WordprocessingCommentsIdsPart commentsIdsPart,
        WordCommentsExtensiblePart commentsExtPart)
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (commentsIdsPart.CommentsIds != null)
        {
            foreach (var c in commentsIdsPart.CommentsIds.Elements<CommentId>())
                if (!string.IsNullOrEmpty(c.DurableId?.Value)) ids.Add(c.DurableId.Value);
        }
        if (commentsExtPart.CommentsExtensible != null)
        {
            foreach (var c in commentsExtPart.CommentsExtensible.Elements<CommentExtensible>())
                if (!string.IsNullOrEmpty(c.DurableId?.Value)) ids.Add(c.DurableId.Value);
        }
        return ids;
    }

    private static string GenerateUniqueHexId(HashSet<string> existing)
    {
        // MS-DOCX requires 8-digit hex values strictly between 00000001 and 7FFFFFFF.
        while (true)
        {
            var candidate = RandomNumberGenerator.GetInt32(1, int.MaxValue).ToString("X8");
            if (existing.Add(candidate))
                return candidate;
        }
    }

    private static void SaveAllCommentParts(
        WordprocessingCommentsPart commentsPart,
        WordprocessingCommentsExPart commentsExPart,
        WordprocessingCommentsIdsPart commentsIdsPart,
        WordCommentsExtensiblePart commentsExtPart)
    {
        commentsPart.Comments?.Save();
        commentsExPart.CommentsEx?.Save();
        commentsIdsPart.CommentsIds?.Save();
        commentsExtPart.CommentsExtensible?.Save();
    }
}
