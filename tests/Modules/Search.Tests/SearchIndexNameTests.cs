using Vitarish.Search.Domain.Models;

namespace Vitarish.Search.Tests;

public sealed class SearchIndexNameTests
{
    [Theory]
    [InlineData("sea.projects")]
    [InlineData("knowledge.suppression-rules_1")]
    public void OrdinaryManagedIndexNamesRemainAvailable(string name)
    {
        Assert.True(SearchIndexName.IsGeneric(name));
    }

    [Fact]
    public void RestrictedNamesAreSingleTargetsButUnavailableToGenericOperations()
    {
        string name = SearchIndexName.RestrictedPrefix + "fixture";
        Assert.True(SearchIndexName.IsSingleIndex(name));
        Assert.False(SearchIndexName.IsGeneric(name));
        Assert.False(SearchIndexName.IsGeneric(name.ToUpperInvariant()));
    }

    [Theory]
    [InlineData("*")]
    [InlineData("_all")]
    [InlineData("sea.projects,restricted.fixture")]
    [InlineData("restricted.*")]
    [InlineData("other-cluster:restricted.fixture")]
    [InlineData("-restricted.fixture")]
    [InlineData("sea/projects")]
    public void ElasticsearchTargetExpressionsAreNotLogicalIndexNames(string name)
    {
        Assert.False(SearchIndexName.IsSingleIndex(name));
        Assert.False(SearchIndexName.IsGeneric(name));
    }
}
