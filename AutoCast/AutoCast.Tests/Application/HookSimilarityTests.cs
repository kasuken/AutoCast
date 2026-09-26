using AutoCast.Application.Content;

namespace AutoCast.Tests.Application;

public sealed class HookSimilarityTests
{
    [Fact]
    public void Jaccard_WhenHooksAreIdentical_ReturnsOne()
    {
        Assert.Equal(1.0, HookSimilarity.Jaccard("How rainbows form", "How rainbows form"));
    }

    [Fact]
    public void Jaccard_IsCaseAndPunctuationInsensitive()
    {
        Assert.Equal(1.0, HookSimilarity.Jaccard("How rainbows form!", "how RAINBOWS form"));
    }

    [Fact]
    public void Jaccard_WhenHooksShareNoWords_ReturnsZero()
    {
        Assert.Equal(0.0, HookSimilarity.Jaccard("How rainbows form", "Why the sky is blue"));
    }

    [Fact]
    public void Jaccard_WhenOneHookIsEmpty_ReturnsZero()
    {
        Assert.Equal(0.0, HookSimilarity.Jaccard("How rainbows form", ""));
    }

    [Fact]
    public void Jaccard_ComputesPartialOverlapExactly()
    {
        // {a,b,c,d} vs {a,b,x,y}: intersection 2, union 6 -> 1/3.
        var similarity = HookSimilarity.Jaccard("a b c d", "a b x y");
        Assert.Equal(1.0 / 3.0, similarity, precision: 10);
    }
}
