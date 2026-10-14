using AlgoTrader.News;

namespace AlgoTrader.UnitTests;

public sealed class NewsPassageSelectionTests
{
    [Test]
    public void Select_LongDocument_PreservesExactOffsetsIncludingLastPassage()
    {
        var text = "HEAD" + new string('x', 100000) + "TAIL";

        var passages = NewsPassageSelector.Select("version", new string('A', 64), text, 4, 1000);

        Assert.That(passages, Has.Length.EqualTo(4));
        Assert.That(passages[0].Start, Is.Zero);
        Assert.That(passages[^1].Text, Does.EndWith("TAIL"));
        foreach (var passage in passages)
        {
            Assert.That(passage.Text, Is.EqualTo(text.Substring(passage.Start, passage.Length)));
        }
    }

    [Test]
    public void Select_EmojiAtBoundaries_UsesExactUtf16OffsetsWithoutSplittingSurrogatePairs()
    {
        var text = "é😀 inflation 😀\n";

        var passages = NewsPassageSelector.Select("version", new string('A', 64), text, 4, 3);

        foreach (var passage in passages)
        {
            Assert.That(passage.Text, Is.EqualTo(text.Substring(passage.Start, passage.Length)));
            Assert.That(char.IsLowSurrogate(passage.Text[0]), Is.False);
            Assert.That(char.IsHighSurrogate(passage.Text[^1]), Is.False);
        }
    }

    [Test]
    public void Select_WholeSmallDocument_PreservesWhitespaceAndRejectsInvalidBounds()
    {
        var text = "  inflation down\n";

        Assert.That(NewsPassageSelector.Select("version", new string('A', 64), text).Single().Text, Is.EqualTo(text));
        Assert.Throws<ArgumentException>(() => NewsPassageSelector.Select("version", new string('A', 64), text, 0));
        Assert.Throws<ArgumentException>(() => NewsPassageSelector.Select("version", new string('A', 64), text, 2, 0));
    }
}
