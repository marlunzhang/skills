using System.Xml.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Wordprocessing;

namespace MiniMaxAIDocx.Core.OpenXml;

/// <summary>
/// Defines canonical child element ordering for key OpenXML parent elements
/// and provides safe reordering utilities that never scramble interleaved
/// document content (paragraphs, tables, runs, hyperlinks, bookmarks, etc.).
/// </summary>
public static class ElementOrder
{
    private static readonly XNamespace MathNs = "http://schemas.openxmlformats.org/officeDocument/2006/math";
    private static readonly XNamespace W14Ns = Ns.W14;
    private static readonly XNamespace W15Ns = Ns.W15;

    // Exact ISO 29500 / OpenXML SDK 3.5.1 CT_Settings child element order (103 slots, namespace-qualified).
    private static readonly string[] SettingsOrder = [
        "w:writeProtection", "w:view", "w:zoom", "w:removePersonalInformation",
        "w:removeDateAndTime", "w:doNotDisplayPageBoundaries", "w:displayBackgroundShape",
        "w:printPostScriptOverText", "w:printFractionalCharacterWidth", "w:printFormsData",
        "w:embedTrueTypeFonts", "w:embedSystemFonts", "w:saveSubsetFonts", "w:saveFormsData",
        "w:mirrorMargins", "w:alignBordersAndEdges", "w:bordersDoNotSurroundHeader",
        "w:bordersDoNotSurroundFooter", "w:gutterAtTop", "w:hideSpellingErrors",
        "w:hideGrammaticalErrors", "w:activeWritingStyle", "w:proofState", "w:formsDesign",
        "w:attachedTemplate", "w:linkStyles", "w:stylePaneFormatFilter", "w:stylePaneSortMethod",
        "w:documentType", "w:mailMerge", "w:revisionView", "w:trackRevisions",
        "w:doNotTrackMoves", "w:doNotTrackFormatting", "w:documentProtection",
        "w:autoFormatOverride", "w:styleLockTheme", "w:styleLockQFSet", "w:defaultTabStop",
        "w:autoHyphenation", "w:consecutiveHyphenLimit", "w:hyphenationZone",
        "w:doNotHyphenateCaps", "w:showEnvelope", "w:summaryLength", "w:clickAndTypeStyle",
        "w:defaultTableStyle", "w:evenAndOddHeaders", "w:bookFoldRevPrinting",
        "w:bookFoldPrinting", "w:bookFoldPrintingSheets", "w:drawingGridHorizontalSpacing",
        "w:drawingGridVerticalSpacing", "w:displayHorizontalDrawingGridEvery",
        "w:displayVerticalDrawingGridEvery", "w:doNotUseMarginsForDrawingGridOrigin",
        "w:drawingGridHorizontalOrigin", "w:drawingGridVerticalOrigin", "w:doNotShadeFormData",
        "w:noPunctuationKerning", "w:characterSpacingControl", "w:printTwoOnOne",
        "w:strictFirstAndLastChars", "w:noLineBreaksAfter", "w:noLineBreaksBefore",
        "w:savePreviewPicture", "w:doNotValidateAgainstSchema", "w:saveInvalidXml",
        "w:ignoreMixedContent", "w:alwaysShowPlaceholderText", "w:doNotDemarcateInvalidXml",
        "w:saveXmlDataOnly", "w:useXSLTWhenSaving", "w:saveThroughXslt", "w:showXMLTags",
        "w:alwaysMergeEmptyNamespace", "w:updateFields", "w:hdrShapeDefaults", "w:footnotePr",
        "w:endnotePr", "w:compat", "w:docVars", "w:rsids", "m:mathPr", "w:uiCompat97To2003",
        "w:attachedSchema", "w:themeFontLang", "w:clrSchemeMapping",
        "w:doNotIncludeSubdocsInStats", "w:doNotAutoCompressPictures", "w:forceUpgrade",
        "w:captions", "w:readModeInkLockDown", "w:schemaLibrary", "w:shapeDefaults",
        "w:decimalSymbol", "w:listSeparator", "w14:docId", "w14:discardImageEditingData",
        "w14:defaultImageDpi", "w14:conflictMode", "w15:chartTrackingRefBased", "w15:docId"
    ];

    // Exact OpenXML SDK 3.5.1 SectionProperties child type names in canonical CT_SectPr order.
    public static readonly string[] SectPrChildOrder = [
        "HeaderReference", "FooterReference", "FootnoteProperties", "EndnoteProperties",
        "SectionType", "PageSize", "PageMargin", "PaperSource", "PageBorders",
        "LineNumberType", "PageNumberType", "Columns", "FormProtection",
        "VerticalTextAlignmentOnPage", "NoEndnote", "TitlePage", "TextDirection",
        "BiDi", "GutterOnRight", "DocGrid", "PrinterSettingsReference",
        "FootnoteColumns", "SectionPropertiesChange"
    ];

    private static readonly Dictionary<string, int> SettingsOrderIndex =
        SettingsOrder.Select((name, idx) => (name, idx))
            .ToDictionary(x => x.name, x => x.idx, StringComparer.Ordinal);

    private static readonly Dictionary<string, string[]> StrictOrderMap = new()
    {
        ["w:style"] = [
            "w:name", "w:aliases", "w:basedOn", "w:next", "w:link", "w:autoRedefine",
            "w:hidden", "w:uiPriority", "w:semiHidden", "w:unhideWhenUsed", "w:qFormat",
            "w:locked", "w:personal", "w:personalCompose", "w:personalReply", "w:rsid",
            "w:pPr", "w:rPr", "w:tblPr", "w:trPr", "w:tcPr", "w:tblStylePr"
        ],
        ["w:pPr"] = [
            "w:pStyle", "w:keepNext", "w:keepLines", "w:pageBreakBefore", "w:framePr",
            "w:widowControl", "w:numPr", "w:suppressLineNumbers", "w:pBdr", "w:shd",
            "w:tabs", "w:suppressAutoHyphens", "w:kinsoku", "w:wordWrap", "w:overflowPunct",
            "w:topLinePunct", "w:autoSpaceDE", "w:autoSpaceDN", "w:bidi", "w:adjustRightInd",
            "w:snapToGrid", "w:spacing", "w:ind", "w:contextualSpacing", "w:mirrorIndents",
            "w:suppressOverlap", "w:jc", "w:textDirection", "w:textAlignment",
            "w:textboxTightWrap", "w:outlineLvl", "w:divId", "w:cnfStyle",
            "w:rPr", "w:sectPr", "w:pPrChange"
        ],
        ["w:rPr"] = [
            "w:rStyle", "w:rFonts", "w:b", "w:bCs", "w:i", "w:iCs", "w:caps", "w:smallCaps",
            "w:strike", "w:dstrike", "w:outline", "w:shadow", "w:emboss", "w:imprint",
            "w:noProof", "w:snapToGrid", "w:vanish", "w:webHidden", "w:color", "w:spacing",
            "w:w", "w:kern", "w:position", "w:sz", "w:szCs", "w:highlight", "w:u",
            "w:effect", "w:bdr", "w:shd", "w:fitText", "w:vertAlign", "w:rtl", "w:cs",
            "w:em", "w:lang", "w:eastAsianLayout", "w:specVanish",
            "w14:glow", "w14:shadow", "w14:reflection", "w14:textOutline", "w14:textFill",
            "w14:scene3d", "w14:props3d", "w14:ligatures", "w14:numForm", "w14:numSpacing",
            "w14:stylisticSets", "w14:cntxtAlts", "w:rPrChange"
        ],
        // CT_ParaRPr (w:pPr/w:rPr) leads with paragraph-mark revision elements and includes w:oMath before w:rPrChange.
        ["w:pPr/w:rPr"] = [
            "w:ins", "w:del", "w:moveFrom", "w:moveTo", "w14:conflictIns", "w14:conflictDel",
            "w:rStyle", "w:rFonts", "w:b", "w:bCs", "w:i", "w:iCs", "w:caps", "w:smallCaps",
            "w:strike", "w:dstrike", "w:outline", "w:shadow", "w:emboss", "w:imprint",
            "w:noProof", "w:snapToGrid", "w:vanish", "w:webHidden", "w:color", "w:spacing",
            "w:w", "w:kern", "w:position", "w:sz", "w:szCs", "w:highlight", "w:u",
            "w:effect", "w:bdr", "w:shd", "w:fitText", "w:vertAlign", "w:rtl", "w:cs",
            "w:em", "w:lang", "w:eastAsianLayout", "w:specVanish",
            "w14:glow", "w14:shadow", "w14:reflection", "w14:textOutline", "w14:textFill",
            "w14:scene3d", "w14:props3d", "w14:ligatures", "w14:numForm", "w14:numSpacing",
            "w14:stylisticSets", "w14:cntxtAlts", "w:oMath", "w:rPrChange"
        ],
        ["w:tblPr"] = [
            "w:tblStyle", "w:tblpPr", "w:tblOverlap", "w:bidiVisual", "w:tblStyleRowBandSize",
            "w:tblStyleColBandSize", "w:tblW", "w:jc", "w:tblCellSpacing", "w:tblInd",
            "w:tblBorders", "w:shd", "w:tblLayout", "w:tblCellMar", "w:tblLook",
            "w:tblCaption", "w:tblDescription", "w:tblPrChange"
        ],
        ["w:trPr"] = [
            "w:cnfStyle", "w:divId", "w:gridBefore", "w:gridAfter", "w:wBefore", "w:wAfter",
            "w:cantSplit", "w:trHeight", "w:tblHeader", "w:tblCellSpacing", "w:jc",
            "w:hidden", "w:ins", "w:del", "w:trPrChange"
        ],
        ["w:tcPr"] = [
            "w:cnfStyle", "w:tcW", "w:gridSpan", "w:hMerge", "w:vMerge", "w:tcBorders",
            "w:shd", "w:noWrap", "w:tcMar", "w:textDirection", "w:tcFitText", "w:vAlign",
            "w:hideMark", "w:headers", "w:cellIns", "w:cellDel", "w:cellMerge", "w:tcPrChange"
        ],
        ["w:sectPr"] = [
            "w:headerReference", "w:footerReference", "w:footnotePr", "w:endnotePr", "w:type",
            "w:pgSz", "w:pgMar", "w:paperSrc", "w:pgBorders", "w:lnNumType", "w:pgNumType",
            "w:cols", "w:formProt", "w:vAlign", "w:noEndnote", "w:titlePg", "w:textDirection",
            "w:bidi", "w:rtlGutter", "w:docGrid", "w:printerSettings", "w15:footnoteColumns",
            "w:sectPrChange"
        ],
        ["w:settings"] = SettingsOrder,
        ["w:tblBorders"] = ["w:top", "w:left", "w:start", "w:bottom", "w:right", "w:end", "w:insideH", "w:insideV"],
        ["w:tcBorders"] = ["w:top", "w:left", "w:start", "w:bottom", "w:right", "w:end", "w:insideH", "w:insideV", "w:tl2br", "w:tr2bl"],
        ["w:pBdr"] = ["w:top", "w:left", "w:start", "w:bottom", "w:right", "w:end", "w:between", "w:bar"],
        ["w:tblCellMar"] = ["w:top", "w:left", "w:start", "w:bottom", "w:right", "w:end"],
        ["w:tcMar"] = ["w:top", "w:left", "w:start", "w:bottom", "w:right", "w:end"],
    };

    /// <summary>
    /// Inserts an element into <see cref="Settings"/> at its exact ISO 29500 / Office
    /// CT_Settings slot (namespace-aware, distinguishing w14:docId from w15:docId).
    /// </summary>
    public static void InsertSettingsChild(Settings settings, OpenXmlElement element)
    {
        var targetKey = GetQualifiedName(element.NamespaceUri, element.LocalName);
        if (!SettingsOrderIndex.TryGetValue(targetKey, out var targetIndex))
        {
            settings.Append(element);
            return;
        }

        OpenXmlElement? insertBefore = null;
        foreach (var child in settings.ChildElements)
        {
            var childKey = GetQualifiedName(child.NamespaceUri, child.LocalName);
            if (SettingsOrderIndex.TryGetValue(childKey, out var childIndex) && childIndex > targetIndex)
            {
                insertBefore = child;
                break;
            }
        }

        if (insertBefore != null)
            settings.InsertBefore(element, insertBefore);
        else
            settings.Append(element);
    }

    // Content containers where non-pinned children are interleaved in document order.
    private static readonly Dictionary<string, (string[] PinFirst, string[] PinLast)> ContainerPins = new()
    {
        ["w:body"] = ([], ["w:sectPr"]),
        ["w:p"] = (["w:pPr"], []),
        ["w:r"] = (["w:rPr"], []),
        ["w:tbl"] = (["w:tblPr", "w:tblGrid"], []),
        ["w:tr"] = (["w:tblPrEx", "w:trPr"], []),
        ["w:tc"] = (["w:tcPr"], []),
    };

    /// <summary>
    /// Returns the canonical child ordering for a given strict-sequence parent element name (e.g. "w:pPr").
    /// Returns null if no strict ordering applies.
    /// </summary>
    public static string[]? GetChildOrder(string parentElement)
    {
        return StrictOrderMap.TryGetValue(parentElement, out var order) ? order : null;
    }

    /// <summary>
    /// Returns true if the element's children are managed by ReorderChildren.
    /// </summary>
    public static bool IsManagedParent(XElement element)
    {
        var qname = GetOrderMapKey(element);
        return StrictOrderMap.ContainsKey(qname) || ContainerPins.ContainsKey(qname);
    }

    /// <summary>
    /// Reorders children of the given XElement according to ISO 29500 rules while
    /// preserving document order for interleaved content containers and keeping
    /// extension elements (e.g. w14:*) before tracked-change elements (*Change).
    /// Returns true if the child order actually changed.
    /// </summary>
    public static bool ReorderChildren(XElement parent)
    {
        var qualifiedName = GetOrderMapKey(parent);
        var children = parent.Elements().ToList();
        if (children.Count <= 1) return false;

        List<XElement> sorted;

        if (ContainerPins.TryGetValue(qualifiedName, out var pins))
        {
            var firstList = new List<XElement>();
            var middleList = new List<XElement>();
            var lastList = new List<XElement>();

            // Preserve original relative order within middle children; pin required head/tail elements.
            foreach (var pinName in pins.PinFirst)
            {
                foreach (var child in children)
                {
                    if (GetQualifiedName(child) == pinName)
                        firstList.Add(child);
                }
            }

            var pinnedSet = new HashSet<string>(pins.PinFirst.Concat(pins.PinLast));
            foreach (var child in children)
            {
                if (!pinnedSet.Contains(GetQualifiedName(child)))
                    middleList.Add(child);
            }

            foreach (var pinName in pins.PinLast)
            {
                foreach (var child in children)
                {
                    if (GetQualifiedName(child) == pinName)
                        lastList.Add(child);
                }
            }

            sorted = [.. firstList, .. middleList, .. lastList];
        }
        else if (StrictOrderMap.TryGetValue(qualifiedName, out var order))
        {
            var orderIndex = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < order.Length; i++)
                orderIndex[order[i]] = i;

            // Place unknown / extension elements (e.g. w14:shadow) BEFORE trailing *Change element
            // so tracked-change elements stay last per ISO 29500.
            int changeSlot = order.Length - 1;
            bool lastIsChange = order.Length > 0 && order[^1].EndsWith("Change", StringComparison.Ordinal);

            int GetSortKey(XElement el, int originalIndex)
            {
                var qname = GetQualifiedName(el);
                if (orderIndex.TryGetValue(qname, out var idx))
                {
                    if (lastIsChange && idx == changeSlot)
                        return (order.Length + 1) * 10000 + originalIndex;
                    return idx * 10000 + originalIndex;
                }
                // Unknown or vendor-extension element: place right before *Change (or at end if none)
                return order.Length * 10000 + originalIndex;
            }

            sorted = children
                .Select((el, i) => (Element: el, Key: GetSortKey(el, i)))
                .OrderBy(x => x.Key)
                .Select(x => x.Element)
                .ToList();
        }
        else
        {
            return false;
        }

        bool changed = false;
        for (int i = 0; i < children.Count; i++)
        {
            if (!ReferenceEquals(children[i], sorted[i]))
            {
                changed = true;
                break;
            }
        }
        if (!changed) return false;

        // Preserve any non-element XML nodes (comments, processing instructions) while replacing elements.
        var nonElements = parent.Nodes().Where(n => n is not XElement).ToList();
        parent.RemoveNodes();
        foreach (var child in sorted)
            parent.Add(child);
        foreach (var node in nonElements)
            parent.Add(node);

        return true;
    }

    private static string GetOrderMapKey(XElement element)
    {
        var qname = GetQualifiedName(element);
        if (qname == "w:rPr" && element.Parent != null && GetQualifiedName(element.Parent) == "w:pPr")
            return "w:pPr/w:rPr";
        return qname;
    }

    private static string GetQualifiedName(XElement element)
        => GetQualifiedName(element.Name.NamespaceName, element.Name.LocalName);

    private static string GetQualifiedName(string namespaceUri, string localName)
    {
        if (namespaceUri == Ns.W.NamespaceName) return $"w:{localName}";
        if (namespaceUri == Ns.R.NamespaceName) return $"r:{localName}";
        if (namespaceUri == Ns.MC.NamespaceName) return $"mc:{localName}";
        if (namespaceUri == W14Ns.NamespaceName) return $"w14:{localName}";
        if (namespaceUri == W15Ns.NamespaceName) return $"w15:{localName}";
        if (namespaceUri == MathNs.NamespaceName) return $"m:{localName}";

        return string.IsNullOrEmpty(namespaceUri) ? localName : $"{{{namespaceUri}}}{localName}";
    }
}
