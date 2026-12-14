using Aprillz.MewUI.Controls;
using Aprillz.MewUI.Rendering.Gdi;

namespace Aprillz.MewUI.Markdown.Test;

[TestClass]
[DoNotParallelize]
public sealed class MarkdownViewerHooksTests
{
    private const string TALL_DOCUMENT = "# Title\n\n" + "paragraph\n\n" + "paragraph\n\n" + "paragraph\n\n" +
        "paragraph\n\n" + "paragraph\n\n" + "paragraph\n\n" + "paragraph\n\n" + "paragraph\n\n" + "paragraph\n\n";

    [TestMethod]
    public void HeadingsExtractLevelsTextDeduplicatedAnchorsAndSourceStart()
    {
        const string source =
            "# Top **Title**\n\n" +
            "Body text.\n\n" +
            "## Repeat `code`\n\n" +
            "### Repeat code\n\n" +
            "### !!!\n\n" +
            "> #### Quoted [Link](https://example.test)\n";

        using var presenter = new MarkdownPresenter { Markdown = source };
        IReadOnlyList<MarkdownHeading> headings = presenter.Headings;

        Assert.HasCount(5, headings);

        Assert.AreEqual("Top Title", headings[0].Text);
        Assert.AreEqual(1, headings[0].Level);
        Assert.AreEqual("top-title", headings[0].Anchor);
        Assert.AreEqual(source.IndexOf("# Top", StringComparison.Ordinal), headings[0].SourceStart);

        Assert.AreEqual("Repeat code", headings[1].Text);
        Assert.AreEqual(2, headings[1].Level);
        Assert.AreEqual("repeat-code", headings[1].Anchor);
        Assert.AreEqual(source.IndexOf("## Repeat", StringComparison.Ordinal), headings[1].SourceStart);

        Assert.AreEqual("Repeat code", headings[2].Text);
        Assert.AreEqual(3, headings[2].Level);
        Assert.AreEqual("repeat-code-2", headings[2].Anchor);
        Assert.AreEqual(source.IndexOf("### Repeat", StringComparison.Ordinal), headings[2].SourceStart);

        Assert.AreEqual("!!!", headings[3].Text);
        Assert.AreEqual(3, headings[3].Level);
        Assert.AreEqual("section", headings[3].Anchor);
        Assert.AreEqual(source.IndexOf("### !!!", StringComparison.Ordinal), headings[3].SourceStart);

        Assert.AreEqual("Quoted Link", headings[4].Text);
        Assert.AreEqual(4, headings[4].Level);
        Assert.AreEqual("quoted-link", headings[4].Anchor);
        Assert.AreEqual(source.IndexOf("#### Quoted", StringComparison.Ordinal), headings[4].SourceStart);

        // Matches ParsedMarkdown.Headings directly.
        Assert.AreSame(presenter.Document.Headings, headings);
    }

    [TestMethod]
    public void DocumentParsedRaisesOncePerActiveSyncDocumentAndIgnoresNoOpReads()
    {
        EnsureGdi();
        int parsedCount = 0;
        IReadOnlyList<MarkdownHeading>? observedHeadings = null;

        using var viewer = new MarkdownViewer();
        viewer.DocumentParsed += () =>
        {
            parsedCount++;
            observedHeadings = viewer.Headings;
        };

        viewer.Markdown = "# First\n\n## Second";
        Layout(viewer);

        Assert.AreEqual(1, parsedCount);
        Assert.IsNotNull(observedHeadings);
        Assert.HasCount(2, observedHeadings);
        Assert.AreEqual("First", observedHeadings[0].Text);
        Assert.AreEqual("Second", observedHeadings[1].Text);

        // Redundant reads, repeated layouts, identical Markdown, and non-reparse properties do not re-raise.
        _ = viewer.Headings;
        _ = viewer.Headings;
        Layout(viewer);
        viewer.Markdown = viewer.Markdown;
        viewer.MarkdownTheme = new MarkdownTheme { BlockSpacing = viewer.MarkdownTheme.BlockSpacing + 2 };
        Layout(viewer);
        Assert.AreEqual(1, parsedCount);

        // Reading Headings before layout parses once and raises once; subsequent layout does not duplicate.
        viewer.Markdown = "# Updated";
        Assert.HasCount(1, viewer.Headings);
        Assert.AreEqual("Updated", viewer.Headings[0].Text);
        Assert.AreEqual(2, parsedCount);

        Layout(viewer);
        Assert.AreEqual(2, parsedCount);

        // Changing Options reparses and raises once.
        viewer.Options = new MarkdownOptions { UseAutoLinks = false };
        Layout(viewer);
        Assert.AreEqual(3, parsedCount);

        viewer.Dispose();
        Assert.IsEmpty(viewer.Headings);
    }

    [TestMethod]
    public void DocumentParsedRaisesForBackgroundParseAndNotOnFailure()
    {
        EnsureGdi();
        int parsedCount = 0;
        IReadOnlyList<MarkdownHeading>? observedHeadings = null;
        Exception? failure = null;

        using var viewer = new MarkdownViewer { ParseDelay = TimeSpan.FromMilliseconds(20) };
        viewer.DocumentParsed += () =>
        {
            parsedCount++;
            observedHeadings = viewer.Headings;
        };
        viewer.ParseFailed += error => failure = error;

        viewer.Markdown = "# First";
        viewer.Markdown = "# Second";
        Assert.IsTrue(viewer.IsParsePending);
        // While pending, reading Headings does not trigger a synchronous parse.
        Assert.IsEmpty(viewer.Headings);
        Assert.AreEqual(0, parsedCount);

        Assert.IsTrue(SpinWait.SpinUntil(() => !viewer.IsParsePending, TimeSpan.FromSeconds(5)));
        Assert.AreEqual(1, parsedCount);
        Assert.IsNotNull(observedHeadings);
        Assert.HasCount(1, observedHeadings);
        Assert.AreEqual("Second", observedHeadings[0].Text);

        // Subsequent layout uses the already-active parsed document without raising again.
        Layout(viewer);
        Assert.AreEqual(1, parsedCount);

        // A failing background parse fires ParseFailed and does not raise DocumentParsed.
        viewer.Options = new MarkdownOptions { ConfigurePipeline = static _ => throw new InvalidOperationException("broken") };
        Assert.IsTrue(SpinWait.SpinUntil(() => !viewer.IsParsePending, TimeSpan.FromSeconds(5)));
        Assert.IsInstanceOfType<InvalidOperationException>(failure);
        Assert.AreEqual(1, parsedCount);
        Assert.AreEqual("Second", viewer.Headings.Single().Text);
    }

    [TestMethod]
    public void NavigateToAnchorWorksForRealizedUnrealizedAndInvalidAnchors()
    {
        EnsureGdi();

        // Non-scrollable presenter has no viewport.
        using var presenter = new MarkdownPresenter { Markdown = "# Heading\n\nBody" };
        presenter.Measure(new Size(320, 200));
        Assert.IsFalse(presenter.NavigateToAnchor("heading"));

        string document = "# Intro\n\n" +
            string.Concat(Enumerable.Range(0, 8).Select(index => $"Intro paragraph {index}.\n\n")) +
            "## Near Heading\n\n" +
            string.Concat(Enumerable.Range(0, 1500).Select(index => $"Filler paragraph {index} with text.\n\n")) +
            "## Far Heading\n\nTail.\n";

        using var viewer = new MarkdownViewer { Markdown = document };
        // Before first layout there is no viewport yet.
        Assert.IsFalse(viewer.NavigateToAnchor("near-heading"));

        Layout(viewer, 400, 300);
        MarkdownBlockHost host = viewer.BlockHost!;

        Assert.IsFalse(viewer.NavigateToAnchor(string.Empty));
        Assert.IsFalse(viewer.NavigateToAnchor("does-not-exist"));

        // Realized anchor navigation.
        Assert.IsNotNull(host.GetRealized(9));
        Assert.IsTrue(viewer.NavigateToAnchor("near-heading"));
        Layout(viewer, 400, 300);
        Assert.IsGreaterThan(0, viewer.VerticalOffset);

        // Unrealized virtualized anchor navigation.
        int farIndex = host.BlockCount - 2;
        Assert.IsNull(host.GetRealized(farIndex));
        Assert.IsTrue(viewer.NavigateToAnchor("far-heading"));
        Layout(viewer, 400, 300);
        Layout(viewer, 400, 300);

        FrameworkElement? farHeading = host.GetRealized(farIndex);
        Assert.IsNotNull(farHeading);
        Assert.IsGreaterThan(1000, viewer.VerticalOffset);
        Assert.IsTrue(farHeading.Bounds.Y >= -1 && farHeading.Bounds.Y < 300, $"farHeading y={farHeading.Bounds.Y}");
    }

    [TestMethod]
    public void ScrollMetricsVerticalOffsetAndScrollChangedForwardAndClamp()
    {
        EnsureGdi();

        // Non-scrollable presenter cleanly falls back to 0.
        using var presenter = new MarkdownPresenter { Markdown = TALL_DOCUMENT };
        presenter.Measure(new Size(240, 80));
        presenter.Arrange(new Rect(0, 0, 240, 80));
        presenter.VerticalOffset = 50;
        Assert.AreEqual(0, presenter.VerticalOffset);
        Assert.AreEqual(0, presenter.ExtentHeight);
        Assert.AreEqual(0, presenter.ViewportHeight);

        // Pending vertical offset before first EnsureTree / layout, with negative clamping.
        var observedOffsets = new List<double>();
        using var viewer = new MarkdownViewer { Markdown = TALL_DOCUMENT };
        viewer.ScrollChanged += () => observedOffsets.Add(viewer.VerticalOffset);

        Assert.AreEqual(0, viewer.ExtentHeight);
        Assert.AreEqual(0, viewer.ViewportHeight);
        viewer.VerticalOffset = -25;
        Assert.AreEqual(0, viewer.VerticalOffset);
        viewer.VerticalOffset = double.NaN;
        Assert.AreEqual(0, viewer.VerticalOffset);
        viewer.VerticalOffset = 40;
        Assert.AreEqual(40, viewer.VerticalOffset);

        Layout(viewer);
        var scroll = (ScrollViewer)viewer.DocumentRoot!;
        Assert.AreEqual(scroll.ExtentHeight, viewer.ExtentHeight);
        Assert.AreEqual(scroll.ViewportHeight, viewer.ViewportHeight);
        Assert.IsGreaterThan(0, viewer.ViewportHeight);
        Assert.IsLessThanOrEqualTo(80, viewer.ViewportHeight);
        Assert.IsGreaterThan(viewer.ViewportHeight, viewer.ExtentHeight);
        Assert.AreEqual(40, viewer.VerticalOffset, 0.5);
        Assert.AreEqual(40, scroll.VerticalOffset, 0.5);
        Assert.HasCount(1, observedOffsets);
        Assert.AreEqual(40, observedOffsets[0], 0.5);

        // Runtime updates clamp and forward ScrollChanged.
        viewer.VerticalOffset = 75;
        Layout(viewer);
        Assert.AreEqual(75, viewer.VerticalOffset, 0.5);
        Assert.IsGreaterThanOrEqualTo(2, observedOffsets.Count);
        Assert.AreEqual(75, observedOffsets[^1], 0.5);

        viewer.VerticalOffset = -10;
        Layout(viewer);
        Assert.AreEqual(0, viewer.VerticalOffset);
        Assert.AreEqual(0, observedOffsets[^1]);

        // Unhooked cleanly on Dispose.
        int countBeforeDispose = observedOffsets.Count;
        viewer.Dispose();
        Assert.HasCount(countBeforeDispose, observedOffsets);
    }

    [TestMethod]
    public void PreserveScrollOnDocumentChangeKeepsOffsetAcrossSyncUpdates()
    {
        EnsureGdi();
        using var viewer = new MarkdownViewer { Markdown = TALL_DOCUMENT };
        Assert.IsFalse(viewer.PreserveScrollOnDocumentChange);

        Layout(viewer);
        var scroll = (ScrollViewer)viewer.DocumentRoot!;
        double restingTop = ContentTop(scroll);
        viewer.VerticalOffset = 40;
        Layout(viewer);
        Assert.AreEqual(40, viewer.VerticalOffset);

        // Default false resets to 0.
        viewer.Markdown = TALL_DOCUMENT + "first\n";
        Layout(viewer);
        Assert.AreEqual(0, viewer.VerticalOffset);

        // Enabled preserves offset without jumping back to 0.
        viewer.PreserveScrollOnDocumentChange = true;
        viewer.VerticalOffset = 40;
        Layout(viewer);
        Assert.AreEqual(40, viewer.VerticalOffset);

        var scrollChangedOffsets = new List<double>();
        viewer.ScrollChanged += () => scrollChangedOffsets.Add(viewer.VerticalOffset);

        viewer.Markdown = TALL_DOCUMENT + "first\n\nsecond\n\nthird\n";
        Assert.AreEqual(40, viewer.VerticalOffset);
        Layout(viewer);

        Assert.AreEqual(40, viewer.VerticalOffset, 0.5);
        Assert.AreEqual(40, scroll.VerticalOffset, 0.5);
        Assert.AreEqual(restingTop - viewer.VerticalOffset, ContentTop(scroll), 0.5);
        Assert.IsFalse(scrollChangedOffsets.Any(static offset => offset == 0),
            $"PreserveScrollOnDocumentChange must not jump to 0 (observed: {string.Join(", ", scrollChangedOffsets)})");

        // Shrinking the document cleanly clamps to the new max offset.
        viewer.Markdown = "Short";
        Layout(viewer);
        Assert.AreEqual(0, viewer.VerticalOffset);
    }

    [TestMethod]
    public void PreserveScrollOnDocumentChangeKeepsOffsetAcrossBackgroundParseUpdates()
    {
        EnsureGdi();
        using var viewer = new MarkdownViewer
        {
            Markdown = TALL_DOCUMENT,
            PreserveScrollOnDocumentChange = true,
            ParseDelay = TimeSpan.FromMilliseconds(20)
        };
        Layout(viewer);
        var scroll = (ScrollViewer)viewer.DocumentRoot!;
        double restingTop = ContentTop(scroll);
        viewer.VerticalOffset = 40;
        Layout(viewer);
        Assert.AreEqual(40, viewer.VerticalOffset);

        var scrollChangedOffsets = new List<double>();
        int parsedCount = 0;
        viewer.ScrollChanged += () => scrollChangedOffsets.Add(viewer.VerticalOffset);
        viewer.DocumentParsed += () => parsedCount++;

        viewer.Markdown = TALL_DOCUMENT + "appended\n\nmore\n";
        Assert.IsTrue(SpinWait.SpinUntil(() => !viewer.IsParsePending, TimeSpan.FromSeconds(5)));

        Assert.AreEqual(1, parsedCount);
        Assert.AreEqual(40, viewer.VerticalOffset, 0.5);
        Layout(viewer);
        Assert.AreEqual(40, viewer.VerticalOffset, 0.5);
        Assert.AreEqual(40, scroll.VerticalOffset, 0.5);
        Assert.AreEqual(restingTop - viewer.VerticalOffset, ContentTop(scroll), 0.5);
        Assert.IsFalse(scrollChangedOffsets.Any(static offset => offset == 0),
            $"Background update with PreserveScrollOnDocumentChange must not jump to 0 (observed: {string.Join(", ", scrollChangedOffsets)})");

        // Turning PreserveScrollOnDocumentChange back off resets to 0 on background parse apply.
        viewer.PreserveScrollOnDocumentChange = false;
        viewer.Markdown = TALL_DOCUMENT + "appended\n\nmore\n\nreset\n";
        Assert.IsTrue(SpinWait.SpinUntil(() => !viewer.IsParsePending, TimeSpan.FromSeconds(5)));
        Layout(viewer);
        Assert.AreEqual(0, viewer.VerticalOffset);
    }

    [TestMethod]
    public void GeneratedFluentExtensionsCoverNewPropertiesAndEvents()
    {
        EnsureGdi();
        int parsed = 0;
        int scrolled = 0;
        using var viewer = new MarkdownViewer()
            .Markdown(TALL_DOCUMENT)
            .PreserveScrollOnDocumentChange()
            .VerticalOffset(40)
            .OnDocumentParsed(() => parsed++)
            .OnScrollChanged(() => scrolled++);

        Layout(viewer);

        Assert.IsTrue(viewer.PreserveScrollOnDocumentChange);
        Assert.AreEqual(40, viewer.VerticalOffset, 0.5);
        Assert.AreEqual(1, parsed);
        Assert.IsGreaterThanOrEqualTo(1, scrolled);
    }

    [TestMethod]
    public void EmptyDocumentMeasuresArrangesAndHandlesBlockHostQueriesSafely()
    {
        EnsureGdi();
        int parsedCount = 0;
        using var viewer = new MarkdownViewer { Markdown = string.Empty };
        viewer.DocumentParsed += () => parsedCount++;
        viewer.VerticalOffset = 50;

        Layout(viewer);

        Assert.AreEqual(1, parsedCount);
        Assert.IsEmpty(viewer.Headings);
        Assert.AreEqual(0, viewer.ExtentHeight);
        Assert.AreEqual(0, viewer.VerticalOffset);
        Assert.IsGreaterThan(0, viewer.ViewportHeight);
        Assert.IsFalse(viewer.NavigateToAnchor("missing"));

        MarkdownBlockHost host = viewer.BlockHost!;
        Assert.AreEqual(0, host.BlockCount);
        Assert.AreEqual(0, host.RealizedCount);
        Assert.AreEqual(-1, host.IndexAt(0));
        Assert.AreEqual(-1, host.IndexAt(120));
        Assert.AreEqual(0, host.GetBlockTop(0));
        Assert.AreEqual(0, host.GetBlockTop(5));
        Assert.IsNull(host.GetRealized(0));
        Assert.IsFalse(host.IsMeasured(0));

        host.SetInitialAnchor(0, 12);
        host.SetInitialOffset(40);
        host.RequestScrollToBlock(0);
        viewer.VerticalOffset = 40;
        Layout(viewer);

        Assert.AreEqual(0, viewer.ExtentHeight);
        Assert.AreEqual(0, viewer.VerticalOffset);

        // Theme change rebuilds an empty host without carrying an invalid anchor.
        viewer.MarkdownTheme = new MarkdownTheme { BlockSpacing = viewer.MarkdownTheme.BlockSpacing + 2 };
        Layout(viewer);
        Assert.AreEqual(0, viewer.BlockHost!.BlockCount);
        Assert.AreEqual(0, viewer.ExtentHeight);
        Assert.AreEqual(0, viewer.VerticalOffset);

        // Whitespace-only content also parses to zero blocks and lays out cleanly.
        viewer.Markdown = "   \n\n\t ";
        Layout(viewer);
        Assert.AreEqual(2, parsedCount);
        Assert.AreEqual(0, viewer.BlockHost!.BlockCount);
        Assert.AreEqual(0, viewer.ExtentHeight);
        Assert.AreEqual(0, viewer.VerticalOffset);

        // Populating an empty viewer renders content normally.
        viewer.Markdown = TALL_DOCUMENT;
        Layout(viewer);
        Assert.AreEqual(3, parsedCount);
        Assert.IsGreaterThan(0, viewer.BlockHost!.BlockCount);
        Assert.IsGreaterThan(viewer.ViewportHeight, viewer.ExtentHeight);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ClearingNonEmptyDocumentToEmptyResetsExtentAndOffset(bool preserveScroll)
    {
        EnsureGdi();
        using var viewer = new MarkdownViewer
        {
            Markdown = TALL_DOCUMENT,
            PreserveScrollOnDocumentChange = preserveScroll
        };

        Layout(viewer);
        viewer.VerticalOffset = 40;
        Layout(viewer);
        Assert.AreEqual(40, viewer.VerticalOffset, 0.5);
        Assert.IsGreaterThan(viewer.ViewportHeight, viewer.ExtentHeight);
        Assert.HasCount(1, viewer.Headings);

        int parsedCount = 0;
        int scrollChangedCount = 0;
        viewer.DocumentParsed += () => parsedCount++;
        viewer.ScrollChanged += () => scrollChangedCount++;

        viewer.Markdown = string.Empty;
        Layout(viewer);

        Assert.AreEqual(1, parsedCount);
        Assert.IsGreaterThanOrEqualTo(1, scrollChangedCount);
        Assert.IsEmpty(viewer.Headings);
        Assert.AreEqual(0, viewer.BlockHost!.BlockCount);
        Assert.AreEqual(0, viewer.BlockHost.RealizedCount);
        Assert.AreEqual(0, viewer.ExtentHeight);
        Assert.AreEqual(0, viewer.VerticalOffset);

        // Setting non-empty Markdown again after clearing starts cleanly at offset 0.
        viewer.Markdown = TALL_DOCUMENT;
        Layout(viewer);
        Assert.AreEqual(2, parsedCount);
        Assert.IsGreaterThan(0, viewer.BlockHost!.BlockCount);
        Assert.IsGreaterThan(viewer.ViewportHeight, viewer.ExtentHeight);
        Assert.AreEqual(0, viewer.VerticalOffset);
    }

    [TestMethod]
    public void ClearingNonEmptyDocumentViaBackgroundParseWithPreserveScrollResetsCleanly()
    {
        EnsureGdi();
        using var viewer = new MarkdownViewer
        {
            Markdown = TALL_DOCUMENT,
            PreserveScrollOnDocumentChange = true,
            ParseDelay = TimeSpan.FromMilliseconds(20)
        };

        Layout(viewer);
        viewer.VerticalOffset = 40;
        Layout(viewer);
        Assert.AreEqual(40, viewer.VerticalOffset, 0.5);

        int parsedCount = 0;
        viewer.DocumentParsed += () => parsedCount++;

        viewer.Markdown = string.Empty;
        Assert.IsTrue(SpinWait.SpinUntil(() => !viewer.IsParsePending, TimeSpan.FromSeconds(5)));

        Layout(viewer);
        Assert.AreEqual(1, parsedCount);
        Assert.IsEmpty(viewer.Headings);
        Assert.AreEqual(0, viewer.BlockHost!.BlockCount);
        Assert.AreEqual(0, viewer.ExtentHeight);
        Assert.AreEqual(0, viewer.VerticalOffset);
    }

    private static void Layout(MarkdownViewer viewer, double width = 240, double height = 80)
    {
        viewer.Measure(new Size(width, height));
        viewer.Arrange(new Rect(0, 0, width, height));
    }

    private static double ContentTop(ScrollViewer scroll) => ((Element)scroll.Content!).Bounds.Y;

    private static void EnsureGdi()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("GDI is Windows-only.");
        }
        GdiBackend.Register();
    }
}
