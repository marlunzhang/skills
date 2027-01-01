using System.Security.Cryptography;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Office2019.Word.Cid;
using DocumentFormat.OpenXml.Office2021.Word.CommentsExt;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

// W15 types for commentsExtended.xml and people.xml (Office 2013+)
using W15CommentEx = DocumentFormat.OpenXml.Office2013.Word.CommentEx;
using W15CommentsEx = DocumentFormat.OpenXml.Office2013.Word.CommentsEx;
using W15Person = DocumentFormat.OpenXml.Office2013.Word.Person;
using W15People = DocumentFormat.OpenXml.Office2013.Word.People;
using W15PresenceInfo = DocumentFormat.OpenXml.Office2013.Word.PresenceInfo;

namespace MiniMaxAIDocx.Core.Samples;

/// <summary>
/// Reference implementations for footnotes, endnotes, comments, bookmarks, and hyperlinks.
///
/// KEY CONCEPTS:
/// - FootnotesPart must contain separator (id=-1) and continuationSeparator (id=0) footnotes.
/// - Comments use up to 5 parts: comments.xml, commentsExtended.xml, commentsIds.xml, commentsExtensible.xml, people.xml.
/// - CommentRangeStart/CommentRangeEnd wrap the commented text; CommentReference goes in a run after CommentRangeEnd.
/// - Bookmarks use BookmarkStart/BookmarkEnd pairs with matching Id attributes.
/// - External hyperlinks require a HyperlinkRelationship in the part's relationships.
/// </summary>
public static class FootnoteAndCommentSamples
{
    // ──────────────────────────────────────────────
    // 1. SetupFootnotesPart — required separator footnotes
    // ──────────────────────────────────────────────

    /// <summary>
    /// Initializes the FootnotesPart with the two REQUIRED special footnotes:
    ///   - id=-1: separator (the short horizontal line between body text and footnotes)
    ///   - id=0:  continuationSeparator (line shown when a footnote spans pages)
    ///
    /// Word will refuse to render footnotes correctly without these.
    /// Call this once before adding any footnotes.
    /// </summary>
    public static FootnotesPart SetupFootnotesPart(MainDocumentPart mainPart)
    {
        var footnotesPart = mainPart.FootnotesPart
            ?? mainPart.AddNewPart<FootnotesPart>();

        footnotesPart.Footnotes = new Footnotes();

        // Separator footnote (id = -1): renders as a short horizontal rule
        var separator = new Footnote { Type = FootnoteEndnoteValues.Separator, Id = -1 };
        separator.Append(new Paragraph(
            new ParagraphProperties(new SpacingBetweenLines { After = "0", Line = "240", LineRule = LineSpacingRuleValues.Auto }),
            new Run(new SeparatorMark())));
        footnotesPart.Footnotes.Append(separator);

        // Continuation separator footnote (id = 0): renders as a full-width rule
        var contSeparator = new Footnote { Type = FootnoteEndnoteValues.ContinuationSeparator, Id = 0 };
        contSeparator.Append(new Paragraph(
            new ParagraphProperties(new SpacingBetweenLines { After = "0", Line = "240", LineRule = LineSpacingRuleValues.Auto }),
            new Run(new ContinuationSeparatorMark())));
        footnotesPart.Footnotes.Append(contSeparator);

        footnotesPart.Footnotes.Save();
        return footnotesPart;
    }

    // ──────────────────────────────────────────────
    // 2. AddFootnote — reference in body + content in part
    // ──────────────────────────────────────────────

    /// <summary>
    /// Adds a footnote with two coordinated pieces:
    ///   1. A FootnoteReference in the body paragraph (superscript number in the text)
    ///   2. A Footnote element in the FootnotesPart (the actual footnote content)
    ///
    /// The footnote id links the two together. IDs must be unique and > 0
    /// (ids -1 and 0 are reserved for separator and continuationSeparator).
    /// </summary>
    public static int AddFootnote(MainDocumentPart mainPart, Paragraph para, string footnoteText)
    {
        // Ensure footnotes part exists with separators
        if (mainPart.FootnotesPart?.Footnotes == null)
        {
            SetupFootnotesPart(mainPart);
        }

        int footnoteId = GetNextFootnoteId(mainPart.FootnotesPart!);

        // 1. Add the footnote reference in the body paragraph
        //    This renders the superscript number (e.g., "1") in the text
        var refRun = new Run(
            new RunProperties(new VerticalTextAlignment { Val = VerticalPositionValues.Superscript }),
            new FootnoteReference { Id = footnoteId });
        para.Append(refRun);

        // 2. Add the footnote content in the FootnotesPart
        var footnote = new Footnote { Id = footnoteId };

        // Footnote paragraph starts with a self-referencing FootnoteReference
        var footnotePara = new Paragraph(
            new ParagraphProperties(new ParagraphStyleId { Val = "FootnoteText" }),
            new Run(
                new RunProperties(new VerticalTextAlignment { Val = VerticalPositionValues.Superscript }),
                new FootnoteReferenceMark()),
            new Run(
                new Text(" " + footnoteText) { Space = SpaceProcessingModeValues.Preserve }));

        footnote.Append(footnotePara);
        mainPart.FootnotesPart!.Footnotes!.Append(footnote);
        mainPart.FootnotesPart.Footnotes.Save();

        return footnoteId;
    }

    // ──────────────────────────────────────────────
    // 3. AddEndnote — same pattern for endnotes
    // ──────────────────────────────────────────────

    /// <summary>
    /// Adds an endnote. Same two-part pattern as footnotes:
    ///   1. EndnoteReference in body paragraph
    ///   2. Endnote element in EndnotesPart
    ///
    /// EndnotesPart also requires separator (id=-1) and continuationSeparator (id=0).
    /// Endnotes appear at the end of the document (or section) rather than page bottom.
    /// </summary>
    public static int AddEndnote(MainDocumentPart mainPart, Paragraph para, string endnoteText)
    {
        // Ensure endnotes part exists with separators
        if (mainPart.EndnotesPart?.Endnotes == null)
        {
            SetupEndnotesPart(mainPart);
        }

        int endnoteId = GetNextEndnoteId(mainPart.EndnotesPart!);

        // 1. Endnote reference in body text
        var refRun = new Run(
            new RunProperties(new VerticalTextAlignment { Val = VerticalPositionValues.Superscript }),
            new EndnoteReference { Id = endnoteId });
        para.Append(refRun);

        // 2. Endnote content in EndnotesPart
        var endnote = new Endnote { Id = endnoteId };
        var endnotePara = new Paragraph(
            new ParagraphProperties(new ParagraphStyleId { Val = "EndnoteText" }),
            new Run(
                new RunProperties(new VerticalTextAlignment { Val = VerticalPositionValues.Superscript }),
                new EndnoteReferenceMark()),
            new Run(
                new Text(" " + endnoteText) { Space = SpaceProcessingModeValues.Preserve }));

        endnote.Append(endnotePara);
        mainPart.EndnotesPart!.Endnotes!.Append(endnote);
        mainPart.EndnotesPart.Endnotes.Save();

        return endnoteId;
    }

    // ──────────────────────────────────────────────
    // 4. SetFootnoteProperties — position, numbering restart
    // ──────────────────────────────────────────────

    /// <summary>
    /// Configures footnote properties on a section:
    ///   - Position: page bottom (default) vs. beneath text
    ///   - Numbering format: decimal, lowerRoman, symbol, etc.
    ///   - Numbering restart: continuous, eachSection, eachPage
    ///
    /// These go inside SectionProperties as w:footnotePr.
    /// </summary>
    public static void SetFootnoteProperties(SectionProperties sectPr)
    {
        // Schema order for CT_FtnProps: pos -> numFmt -> numStart -> numRestart
        var footnotePr = new FootnoteProperties();

        // Position: PageBottom is default; BeneathText puts them right after text
        footnotePr.Append(new FootnotePosition { Val = FootnotePositionValues.PageBottom });

        // Numbering format: decimal (1, 2, 3...)
        footnotePr.Append(new NumberingFormat { Val = NumberFormatValues.Decimal });

        // Starting number (must precede numRestart)
        footnotePr.Append(new NumberingStart { Val = 1 });

        // Restart numbering each section (alternatives: Continuous, EachPage)
        footnotePr.Append(new NumberingRestart { Val = RestartNumberValues.EachSection });

        // Replace existing FootnoteProperties and insert after headerReference/footerReference
        sectPr.GetFirstChild<FootnoteProperties>()?.Remove();
        var insertBefore = sectPr.ChildElements
            .FirstOrDefault(e => e is not HeaderReference && e is not FooterReference);
        if (insertBefore != null)
            sectPr.InsertBefore(footnotePr, insertBefore);
        else
            sectPr.Append(footnotePr);
    }

    // ──────────────────────────────────────────────
    // 5. SetupCommentSystem — all 5 parts
    // ──────────────────────────────────────────────

    /// <summary>
    /// Initializes the complete comment system with all 5 parts:
    ///   1. WordprocessingCommentsPart — comments.xml (the Comment elements)
    ///   2. WordprocessingCommentsExPart — commentsExtended.xml (reply threading, done state)
    ///   3. WordprocessingCommentsIdsPart — commentsIds.xml (durable ID mapping)
    ///   4. WordCommentsExtensiblePart — commentsExtensible.xml (UTC timestamp metadata)
    ///   5. WordprocessingPeoplePart — people.xml (author identities)
    ///
    /// Keep all present parts consistent: comments.xml plus document markers is the
    /// minimum for a working comment; modern Word uses the extended parts for reply
    /// threading/resolved state and people.xml for author identities.
    /// </summary>
    public static void SetupCommentSystem(MainDocumentPart mainPart)
    {
        // Part 1: comments.xml
        var commentsPart = mainPart.WordprocessingCommentsPart ?? mainPart.AddNewPart<WordprocessingCommentsPart>();
        if (commentsPart.Comments == null)
        {
            commentsPart.Comments = new Comments();
            commentsPart.Comments.Save();
        }

        // Part 2: commentsExtended.xml — for reply threading and done/resolved state (W15)
        var commentsExPart = mainPart.WordprocessingCommentsExPart ?? mainPart.AddNewPart<WordprocessingCommentsExPart>();
        if (commentsExPart.CommentsEx == null)
        {
            commentsExPart.CommentsEx = new W15CommentsEx();
            commentsExPart.CommentsEx.Save();
        }

        // Part 3: commentsIds.xml — durable comment identifiers (W16CID)
        var commentsIdsPart = mainPart.WordprocessingCommentsIdsPart ?? mainPart.AddNewPart<WordprocessingCommentsIdsPart>();
        if (commentsIdsPart.CommentsIds == null)
        {
            commentsIdsPart.CommentsIds = new CommentsIds();
            commentsIdsPart.CommentsIds.Save();
        }

        // Part 4: commentsExtensible.xml — UTC timestamps keyed by durableId (W16CEX)
        var commentsExtPart = mainPart.WordCommentsExtensiblePart ?? mainPart.AddNewPart<WordCommentsExtensiblePart>();
        if (commentsExtPart.CommentsExtensible == null)
        {
            commentsExtPart.CommentsExtensible = new CommentsExtensible();
            commentsExtPart.CommentsExtensible.Save();
        }

        // Part 5: people.xml — author info for comments (W15)
        var peoplePart = mainPart.WordprocessingPeoplePart ?? mainPart.AddNewPart<WordprocessingPeoplePart>();
        if (peoplePart.People == null)
        {
            peoplePart.People = new W15People();
            peoplePart.People.Save();
        }
    }

    // ──────────────────────────────────────────────
    // 6. AddComment — full comment with range markers
    // ──────────────────────────────────────────────

    /// <summary>
    /// Adds a comment anchored to an entire paragraph with coordinated elements across
    /// document.xml, comments.xml, commentsExtended.xml, commentsIds.xml, commentsExtensible.xml,
    /// and people.xml.
    ///
    /// In the document body (inside the paragraph, AFTER w:pPr):
    ///   1. CommentRangeStart { Id = commentId } — before commented content
    ///   2. CommentRangeEnd   { Id = commentId } — after commented content
    ///   3. Run containing CommentReference { Id = commentId } — immediately after RangeEnd
    /// </summary>
    public static int AddComment(MainDocumentPart mainPart, Paragraph para, string author, string text)
    {
        SetupCommentSystem(mainPart);

        var commentsPart = mainPart.WordprocessingCommentsPart!;
        var commentsExPart = mainPart.WordprocessingCommentsExPart!;
        var commentsIdsPart = mainPart.WordprocessingCommentsIdsPart!;
        var commentsExtPart = mainPart.WordCommentsExtensiblePart!;

        int commentId = GetNextCommentId(commentsPart);
        string idStr = commentId.ToString();
        DateTime nowUtc = DateTime.UtcNow;
        string paraId = GenerateParaId();
        string durableId = GenerateParaId();

        // Insert CommentRangeStart AFTER w:pPr so paragraph properties stay first child
        var rangeStart = new CommentRangeStart { Id = idStr };
        var pPr = para.GetFirstChild<ParagraphProperties>();
        if (pPr != null)
            pPr.InsertAfterSelf(rangeStart);
        else
            para.PrependChild(rangeStart);

        // Append CommentRangeEnd + CommentReference after content
        para.Append(new CommentRangeEnd { Id = idStr });
        para.Append(new Run(
            new RunProperties(
                new RunStyle { Val = "CommentReference" }),
            new CommentReference { Id = idStr }));

        // Create the comment content in comments.xml with w14:paraId for modern threading
        var commentPara = new Paragraph(
            new ParagraphProperties(new ParagraphStyleId { Val = "CommentText" }),
            new Run(
                new RunProperties(new RunStyle { Val = "CommentReference" }),
                new AnnotationReferenceMark()),
            new Run(new Text(text) { Space = SpaceProcessingModeValues.Preserve }))
        {
            ParagraphId = paraId,
            TextId = "77777777"
        };

        var comment = new Comment(commentPara)
        {
            Id = idStr,
            Author = author,
            Date = nowUtc,
            Initials = GetInitials(author)
        };

        commentsPart.Comments!.Append(comment);
        commentsPart.Comments.Save();

        commentsExPart.CommentsEx!.Append(new W15CommentEx
        {
            ParaId = paraId,
            Done = false
        });
        commentsExPart.CommentsEx.Save();

        commentsIdsPart.CommentsIds!.Append(new CommentId
        {
            ParaId = paraId,
            DurableId = durableId
        });
        commentsIdsPart.CommentsIds.Save();

        commentsExtPart.CommentsExtensible!.Append(new CommentExtensible
        {
            DurableId = durableId,
            DateUtc = nowUtc
        });
        commentsExtPart.CommentsExtensible.Save();

        // Register author in people.xml
        EnsurePersonEntry(mainPart, author);

        return commentId;
    }

    // ──────────────────────────────────────────────
    // 7. AddCommentReply — reply via commentsExtended
    // ──────────────────────────────────────────────

    /// <summary>
    /// Adds a reply to an existing comment. Replies are threaded via commentsExtended.xml
    /// which links the reply's paraId to the parent comment's paraId using w15:paraIdParent.
    ///
    /// The reply is a separate Comment element in comments.xml (with its own unique id),
    /// but it does NOT get CommentRangeStart/End markers in the document body.
    /// The threading relationship is purely in commentsExtended.xml.
    /// </summary>
    public static int AddCommentReply(MainDocumentPart mainPart, int parentCommentId, string author, string replyText)
    {
        SetupCommentSystem(mainPart);

        var commentsPart = mainPart.WordprocessingCommentsPart!;
        var commentsExPart = mainPart.WordprocessingCommentsExPart!;
        var commentsIdsPart = mainPart.WordprocessingCommentsIdsPart!;
        var commentsExtPart = mainPart.WordCommentsExtensiblePart!;

        var parentComment = commentsPart.Comments!.Elements<Comment>()
            .FirstOrDefault(c => c.Id?.Value == parentCommentId.ToString())
            ?? throw new InvalidOperationException($"Parent comment '{parentCommentId}' not found.");

        // Ensure parent comment has a valid w14:paraId and matching tracking entries
        var parentPara = parentComment.Elements<Paragraph>().LastOrDefault();
        if (parentPara == null)
        {
            parentPara = new Paragraph();
            parentComment.Append(parentPara);
        }
        string parentParaId = parentPara.ParagraphId?.Value ?? "";
        if (string.IsNullOrEmpty(parentParaId))
        {
            parentParaId = GenerateParaId();
            parentPara.ParagraphId = parentParaId;
            parentPara.TextId ??= "77777777";
        }
        if (!commentsExPart.CommentsEx!.Elements<W15CommentEx>()
            .Any(e => string.Equals(e.ParaId?.Value, parentParaId, StringComparison.OrdinalIgnoreCase)))
        {
            commentsExPart.CommentsEx.Append(new W15CommentEx { ParaId = parentParaId, Done = false });
        }
        if (!commentsIdsPart.CommentsIds!.Elements<CommentId>()
            .Any(e => string.Equals(e.ParaId?.Value, parentParaId, StringComparison.OrdinalIgnoreCase)))
        {
            string parentDurableId = GenerateParaId();
            commentsIdsPart.CommentsIds.Append(new CommentId { ParaId = parentParaId, DurableId = parentDurableId });
            commentsExtPart.CommentsExtensible!.Append(new CommentExtensible { DurableId = parentDurableId, DateUtc = DateTime.UtcNow });
        }

        int replyId = GetNextCommentId(commentsPart);
        string replyIdStr = replyId.ToString();
        DateTime nowUtc = DateTime.UtcNow;
        string replyParaId = GenerateParaId();
        string replyDurableId = GenerateParaId();

        var replyPara = new Paragraph(
            new ParagraphProperties(new ParagraphStyleId { Val = "CommentText" }),
            new Run(
                new RunProperties(new RunStyle { Val = "CommentReference" }),
                new AnnotationReferenceMark()),
            new Run(new Text(replyText) { Space = SpaceProcessingModeValues.Preserve }))
        {
            ParagraphId = replyParaId,
            TextId = "77777777"
        };

        var reply = new Comment(replyPara)
        {
            Id = replyIdStr,
            Author = author,
            Date = nowUtc,
            Initials = GetInitials(author)
        };

        commentsPart.Comments.Append(reply);
        commentsPart.Comments.Save();

        commentsExPart.CommentsEx.Append(new W15CommentEx
        {
            ParaId = replyParaId,
            ParaIdParent = parentParaId,
            Done = false
        });
        commentsExPart.CommentsEx.Save();

        commentsIdsPart.CommentsIds.Append(new CommentId
        {
            ParaId = replyParaId,
            DurableId = replyDurableId
        });
        commentsIdsPart.CommentsIds.Save();

        commentsExtPart.CommentsExtensible!.Append(new CommentExtensible
        {
            DurableId = replyDurableId,
            DateUtc = nowUtc
        });
        commentsExtPart.CommentsExtensible.Save();

        EnsurePersonEntry(mainPart, author);

        return replyId;
    }

    // ──────────────────────────────────────────────
    // 8. DeleteComment — remove from all parts + markers
    // ──────────────────────────────────────────────

    /// <summary>
    /// Completely removes a comment from the document by cleaning up all locations:
    ///   1. CommentRangeStart/End and CommentReference run from document body
    ///   2. Comment element from comments.xml
    ///   3. Matching CommentEx entry from commentsExtended.xml
    ///   4. Matching CommentId entry from commentsIds.xml
    ///   5. Matching CommentExtensible entry from commentsExtensible.xml
    ///
    /// Failing to remove from all locations causes Word to show repair prompts.
    /// </summary>
    public static void DeleteComment(MainDocumentPart mainPart, int commentId)
    {
        string idStr = commentId.ToString();

        // 1. Remove markers from document body
        var body = mainPart.Document?.Body;
        if (body != null)
        {
            foreach (var start in body.Descendants<CommentRangeStart>()
                .Where(s => s.Id?.Value == idStr).ToList())
            {
                start.Remove();
            }

            foreach (var end in body.Descendants<CommentRangeEnd>()
                .Where(e => e.Id?.Value == idStr).ToList())
            {
                end.Remove();
            }

            foreach (var reference in body.Descendants<CommentReference>()
                .Where(r => r.Id?.Value == idStr).ToList())
            {
                var parentRun = reference.Parent as Run;
                reference.Remove();
                if (parentRun != null && !parentRun.ChildElements.Any(c => c is not RunProperties))
                {
                    parentRun.Remove();
                }
            }
        }

        // 2. Collect w14:paraId values BEFORE removing from comments.xml
        var deletedParaIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var commentsPart = mainPart.WordprocessingCommentsPart;
        if (commentsPart?.Comments != null)
        {
            var comment = commentsPart.Comments.Elements<Comment>()
                .FirstOrDefault(c => c.Id?.Value == idStr);
            if (comment != null)
            {
                foreach (var p in comment.Descendants<Paragraph>())
                {
                    if (!string.IsNullOrEmpty(p.ParagraphId?.Value))
                        deletedParaIds.Add(p.ParagraphId.Value);
                }
                comment.Remove();
                commentsPart.Comments.Save();
            }
        }

        // 3. Remove matching entries from commentsExtended.xml (and detach orphaned parent links)
        var commentsExPart = mainPart.WordprocessingCommentsExPart;
        if (commentsExPart?.CommentsEx != null && deletedParaIds.Count > 0)
        {
            foreach (var entry in commentsExPart.CommentsEx.Elements<W15CommentEx>().ToList())
            {
                if (entry.ParaId?.Value != null && deletedParaIds.Contains(entry.ParaId.Value))
                {
                    entry.Remove();
                }
                else if (entry.ParaIdParent?.Value != null && deletedParaIds.Contains(entry.ParaIdParent.Value))
                {
                    entry.ParaIdParent = null;
                }
            }
            commentsExPart.CommentsEx.Save();
        }

        // 4. Collect durableIds and remove matching entries from commentsIds.xml
        var deletedDurableIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var commentsIdsPart = mainPart.WordprocessingCommentsIdsPart;
        if (commentsIdsPart?.CommentsIds != null && deletedParaIds.Count > 0)
        {
            foreach (var entry in commentsIdsPart.CommentsIds.Elements<CommentId>().ToList())
            {
                if (entry.ParaId?.Value != null && deletedParaIds.Contains(entry.ParaId.Value))
                {
                    if (!string.IsNullOrEmpty(entry.DurableId?.Value))
                        deletedDurableIds.Add(entry.DurableId.Value);
                    entry.Remove();
                }
            }
            commentsIdsPart.CommentsIds.Save();
        }

        // 5. Remove matching entries from commentsExtensible.xml
        var commentsExtPart = mainPart.WordCommentsExtensiblePart;
        if (commentsExtPart?.CommentsExtensible != null && deletedDurableIds.Count > 0)
        {
            foreach (var entry in commentsExtPart.CommentsExtensible.Elements<CommentExtensible>().ToList())
            {
                if (entry.DurableId?.Value != null && deletedDurableIds.Contains(entry.DurableId.Value))
                {
                    entry.Remove();
                }
            }
            commentsExtPart.CommentsExtensible.Save();
        }
    }

    // ──────────────────────────────────────────────
    // 9. AddBookmark — BookmarkStart + BookmarkEnd
    // ──────────────────────────────────────────────

    /// <summary>
    /// Adds a bookmark spanning the entire paragraph content.
    ///
    /// Structure:
    ///   &lt;w:pPr&gt;...&lt;/w:pPr&gt;
    ///   &lt;w:bookmarkStart w:id="1" w:name="my_bookmark"/&gt;
    ///   ... paragraph content ...
    ///   &lt;w:bookmarkEnd w:id="1"/&gt;
    ///
    /// The id must be unique across all bookmarks in the document.
    /// The name is used to reference the bookmark in REF fields and hyperlinks.
    /// Bookmark names are case-insensitive and cannot contain spaces.
    /// </summary>
    public static void AddBookmark(Paragraph para, string bookmarkName, int bookmarkId)
    {
        string idStr = bookmarkId.ToString();

        // Insert BookmarkStart AFTER w:pPr so paragraph properties stay first child
        var bookmarkStart = new BookmarkStart { Id = idStr, Name = bookmarkName };
        var pPr = para.GetFirstChild<ParagraphProperties>();
        if (pPr != null)
            pPr.InsertAfterSelf(bookmarkStart);
        else
            para.PrependChild(bookmarkStart);

        // Append BookmarkEnd at the end of the paragraph
        para.Append(new BookmarkEnd { Id = idStr });
    }

    // ──────────────────────────────────────────────
    // 10. AddInternalHyperlink — Hyperlink with Anchor
    // ──────────────────────────────────────────────

    /// <summary>
    /// Adds a hyperlink that jumps to a bookmark within the same document.
    ///
    /// Uses the Anchor property (NOT a relationship) to reference the bookmark name.
    /// The run inside the Hyperlink should have "Hyperlink" character style for blue underline.
    ///
    /// Structure:
    ///   &lt;w:hyperlink w:anchor="bookmarkName"&gt;
    ///     &lt;w:r&gt;&lt;w:rPr&gt;&lt;w:rStyle w:val="Hyperlink"/&gt;&lt;/w:rPr&gt;&lt;w:t&gt;Click here&lt;/w:t&gt;&lt;/w:r&gt;
    ///   &lt;/w:hyperlink&gt;
    /// </summary>
    public static Hyperlink AddInternalHyperlink(Paragraph para, string bookmarkName)
    {
        var hyperlink = new Hyperlink { Anchor = bookmarkName };

        hyperlink.Append(new Run(
            new RunProperties(
                new RunStyle { Val = "Hyperlink" },
                new Color { Val = "0563C1", ThemeColor = ThemeColorValues.Hyperlink }),
            new Text(bookmarkName) { Space = SpaceProcessingModeValues.Preserve }));

        para.Append(hyperlink);
        return hyperlink;
    }

    // ──────────────────────────────────────────────
    // 11. AddExternalHyperlink — Hyperlink with relationship
    // ──────────────────────────────────────────────

    /// <summary>
    /// Adds a hyperlink to an external URL.
    ///
    /// Unlike internal hyperlinks, external ones require a HyperlinkRelationship
    /// in the part's .rels file. The Hyperlink element references the relationship Id.
    ///
    /// Steps:
    ///   1. Create a HyperlinkRelationship with the URL (isExternal: true)
    ///   2. Create a Hyperlink element with Id = relationship Id
    ///   3. Style the run with "Hyperlink" character style
    /// </summary>
    public static Hyperlink AddExternalHyperlink(MainDocumentPart mainPart, Paragraph para, string url, string displayText)
    {
        // Step 1: Create the relationship (external = true)
        var relationship = mainPart.AddHyperlinkRelationship(new Uri(url, UriKind.Absolute), isExternal: true);

        // Step 2: Create the Hyperlink element referencing the relationship
        var hyperlink = new Hyperlink { Id = relationship.Id };

        // Step 3: Styled run inside the hyperlink
        hyperlink.Append(new Run(
            new RunProperties(
                new RunStyle { Val = "Hyperlink" },
                new Color { Val = "0563C1", ThemeColor = ThemeColorValues.Hyperlink },
                new Underline { Val = UnderlineValues.Single }),
            new Text(displayText) { Space = SpaceProcessingModeValues.Preserve }));

        para.Append(hyperlink);
        return hyperlink;
    }

    // ──────────────────────────────────────────────
    // Private helpers
    // ──────────────────────────────────────────────

    private static EndnotesPart SetupEndnotesPart(MainDocumentPart mainPart)
    {
        var endnotesPart = mainPart.EndnotesPart
            ?? mainPart.AddNewPart<EndnotesPart>();

        endnotesPart.Endnotes = new Endnotes();

        var separator = new Endnote { Type = FootnoteEndnoteValues.Separator, Id = -1 };
        separator.Append(new Paragraph(
            new ParagraphProperties(new SpacingBetweenLines { After = "0", Line = "240", LineRule = LineSpacingRuleValues.Auto }),
            new Run(new SeparatorMark())));
        endnotesPart.Endnotes.Append(separator);

        var contSeparator = new Endnote { Type = FootnoteEndnoteValues.ContinuationSeparator, Id = 0 };
        contSeparator.Append(new Paragraph(
            new ParagraphProperties(new SpacingBetweenLines { After = "0", Line = "240", LineRule = LineSpacingRuleValues.Auto }),
            new Run(new ContinuationSeparatorMark())));
        endnotesPart.Endnotes.Append(contSeparator);

        endnotesPart.Endnotes.Save();
        return endnotesPart;
    }

    private static int GetNextFootnoteId(FootnotesPart footnotesPart)
    {
        int maxId = 0;
        if (footnotesPart.Footnotes != null)
        {
            foreach (var fn in footnotesPart.Footnotes.Elements<Footnote>())
            {
                if (fn.Id?.Value != null && fn.Id.Value > maxId)
                    maxId = (int)fn.Id.Value;
            }
        }
        return maxId + 1;
    }

    private static int GetNextEndnoteId(EndnotesPart endnotesPart)
    {
        int maxId = 0;
        if (endnotesPart.Endnotes != null)
        {
            foreach (var en in endnotesPart.Endnotes.Elements<Endnote>())
            {
                if (en.Id?.Value != null && en.Id.Value > maxId)
                    maxId = (int)en.Id.Value;
            }
        }
        return maxId + 1;
    }

    private static int GetNextCommentId(WordprocessingCommentsPart commentsPart)
    {
        int maxId = 0;
        if (commentsPart.Comments != null)
        {
            foreach (var c in commentsPart.Comments.Elements<Comment>())
            {
                if (c.Id?.Value != null && int.TryParse(c.Id.Value, out int id) && id > maxId)
                    maxId = id;
            }
        }
        return maxId + 1;
    }

    private static string GetInitials(string author)
    {
        if (string.IsNullOrWhiteSpace(author)) return "A";
        var parts = author.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return string.Concat(parts.Select(p => p[..1].ToUpperInvariant()));
    }

    private static string GenerateParaId()
    {
        // paraId / durableId is an 8-character uppercase hex string strictly between 00000001 and 7FFFFFFE
        return RandomNumberGenerator.GetInt32(1, 0x7FFFFFFF).ToString("X8");
    }

    private static void EnsurePersonEntry(MainDocumentPart mainPart, string author)
    {
        var peoplePart = mainPart.WordprocessingPeoplePart;
        if (peoplePart?.People == null) return;

        // Check if this author already has an entry
        bool exists = peoplePart.People.Elements<W15Person>()
            .Any(p => p.Author?.Value == author);

        if (!exists)
        {
            var person = new W15Person { Author = author };
            // PresenceInfo — the provider/userId for the author's identity
            person.Append(new W15PresenceInfo
            {
                ProviderId = "None",
                UserId = author
            });
            peoplePart.People.Append(person);
            peoplePart.People.Save();
        }
    }
}
