using System.Reflection;
using MaiksB.Studio.Persistence;
using Microsoft.Data.Sqlite;

namespace MaiksB.Studio.Tests;

public sealed class WorkspaceRoleBoundaryTests
{
    [Fact]
    [Trait("Suite", "Unit")]
    public void SqlAdaptersReceiveOnlyTheirBoundDatabaseOpener()
    {
        AssertAdapterOpener(typeof(WorkspaceValuesStore), typeof(IWorkspaceDatabaseOpener));
        AssertAdapterOpener(typeof(DerivedIndexStore), typeof(IIndexDatabaseOpener));
        AssertAdapterOpener(typeof(DerivedEmbeddingCacheStore), typeof(IIndexDatabaseOpener));
        Assert.NotEqual(typeof(IWorkspaceDatabaseOpener), typeof(IIndexDatabaseOpener));
    }

    private static void AssertAdapterOpener(Type adapter, Type expectedOpener)
    {
        var constructor = Assert.Single(adapter.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic));
        var parameter = Assert.Single(constructor.GetParameters());
        Assert.Equal(expectedOpener, parameter.ParameterType);
        var open = Assert.Single(expectedOpener.GetMethods());
        Assert.Equal("Open", open.Name);
        Assert.Equal(typeof(SqliteConnection), open.ReturnType);
        Assert.Empty(expectedOpener.GetProperties());
    }
}
