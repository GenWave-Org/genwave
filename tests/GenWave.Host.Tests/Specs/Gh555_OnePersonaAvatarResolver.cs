using System.Reflection;
using GenWave.Host.Api;
using GenWave.Host.Catalog;

namespace GenWave.Host.Tests.Specs;

// gh-#555: the face the trust modal shows and the face adoption installs come from one resolver, so they can't drift.
public static class FeatureOnePersonaAvatarResolver
{
    static CatalogAssetRef Asset(string path) => new(path, new string('f', 64), 1);

    public sealed class ScenarioTheResolverRule
    {
        [Fact]
        public void NoAssetsMeansNoFace() => Assert.Null(CatalogIndexValidator.ResolvePersonaAvatarFile([]));

        [Fact]
        public void OneAssetIsTheFaceByItsBareFileName() =>
            Assert.Equal("nova-q.avatar.png",
                CatalogIndexValidator.ResolvePersonaAvatarFile([Asset("entries/personas/nova-q/nova-q.avatar.png")]));

        [Fact]
        public void TwoAssetsAreNeverGuessedBetween() =>
            Assert.Null(CatalogIndexValidator.ResolvePersonaAvatarFile([Asset("a/one.avatar.png"), Asset("a/two.avatar.png")]));
    }

    public sealed class ScenarioThereIsOneCopy
    {
        [Theory]
        [InlineData(typeof(CatalogController))]
        [InlineData(typeof(CatalogPersonaAvatarInstaller))]
        public void TheShowSideAndTheInstallSideKeepNoCopyOfTheirOwn(Type type) =>
            Assert.Null(type.GetMethod(
                "ResolvePersonaAvatarFile", BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic));
    }
}
