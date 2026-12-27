namespace IrcClient.Core.Tests;

public class ServerFeaturesTests
{
    [Theory]
    [InlineData("ascii")]
    [InlineData("rfc1459")]
    [InlineData("strict-rfc1459")]
    public void CompareAndSameAgreeWithFold(string mapping)
    {
        var features = new ServerFeatures();
        features.Apply([$"CASEMAPPING={mapping}"]);
        string[] names = ["", "a", "A", "ab", "Ab[", "aB{", "a]", "a}", "a\\", "a|", "a~", "a^", "a_", "Zoe", "zoe1", "Ä", "ä"];

        foreach (var a in names)
            foreach (var b in names)
            {
                Assert.Equal(Math.Sign(string.CompareOrdinal(features.Fold(a), features.Fold(b))), Math.Sign(features.Compare(a, b)));
                Assert.Equal(features.Fold(a) == features.Fold(b), features.Same(a, b));
            }
    }
}
