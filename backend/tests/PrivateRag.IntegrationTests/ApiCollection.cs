namespace PrivateRag.IntegrationTests;

/// <summary>
/// One <see cref="ApiFixture"/> (database, migrations, API host) shared by all integration
/// test classes. Without it each class would start its own fixture, and concurrent fixtures
/// on the same external database race (for example on <c>CREATE EXTENSION</c>).
/// </summary>
[CollectionDefinition(Name)]
public sealed class ApiCollection : IClassFixture<ApiFixture>
{
    public const string Name = "Api";
}
