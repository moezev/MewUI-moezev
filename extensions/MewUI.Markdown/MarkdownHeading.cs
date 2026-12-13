namespace Aprillz.MewUI.Markdown;

/// <summary>Describes a heading extracted from a parsed Markdown document.</summary>
/// <param name="Text">The plain joined text of the heading spans.</param>
/// <param name="Level">The heading level (1 through 6).</param>
/// <param name="Anchor">The deduplicated anchor slug for navigating to this heading.</param>
/// <param name="SourceStart">The start of the heading in the Markdown source in UTF-16 code units, or -1 when unavailable.</param>
public sealed record MarkdownHeading(string Text, int Level, string Anchor, int SourceStart);
