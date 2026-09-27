using System.Security.Cryptography;
using System.Text;
using AutoCast.Application.Abstractions;
using AutoCast.Application.Storage;
using AutoCast.Domain.Channels;
using AutoCast.Domain.Enums;
using AutoCast.Infrastructure.Storage;
using AutoCast.Providers.Common;
using AutoCast.Providers.Storage;
using AutoCast.Tests.Domain;
using AutoCast.Tests.Support.Fakes;
using DomainProduction = AutoCast.Domain.Productions.Production;
using DomainProductionAsset = AutoCast.Domain.Productions.ProductionAsset;

namespace AutoCast.Tests.Application.Storage;

public sealed class ProductionAssetBrowserServiceTests : IDisposable
{
    private const string OwnerUserId = "owner-user";
    private const string OtherUserId = "other-user";

    private readonly string _root;
    private readonly IAssetStorage _assetStorage;

    public ProductionAssetBrowserServiceTests()
    {
        _root = Path.Combine(Path.GetTempPath(), $"autocast-asset-browser-{Guid.NewGuid():N}");
        _assetStorage = new LocalFileSystemAssetStorage(_root);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public async Task Listing_assets_for_a_production_with_none_yet_returns_an_empty_list_not_an_error()
    {
        var (service, channel, production) = CreateFixture();

        var assets = await service.ListAssetsAsync(production.Id, channel.OwnerUserId, Options(), CancellationToken.None);

        Assert.Empty(assets);
    }

    [Fact]
    public async Task Listing_assets_for_an_unknown_production_id_is_indistinguishable_from_unauthorized()
    {
        var (service, channel, _) = CreateFixture();

        await Assert.ThrowsAsync<ProductionNotFoundException>(() =>
            service.ListAssetsAsync(Guid.NewGuid(), channel.OwnerUserId, Options(), CancellationToken.None));
    }

    [Fact]
    public async Task Listing_assets_for_a_production_owned_by_another_user_fails_the_same_way_as_not_found()
    {
        var (service, _, production) = CreateFixture();

        var exception = await Assert.ThrowsAsync<ProductionNotFoundException>(() =>
            service.ListAssetsAsync(production.Id, OtherUserId, Options(), CancellationToken.None));

        // The message is generic and gives no hint that the production actually exists.
        Assert.Equal("The production was not found.", exception.Message);
    }

    [Fact]
    public async Task An_asset_with_matching_content_in_storage_is_reported_available()
    {
        var (service, channel, production) = CreateFixture();
        var asset = await AddAndUploadAssetAsync(production, "topic body", uploadDifferentContent: false);

        var assets = await service.ListAssetsAsync(production.Id, channel.OwnerUserId, Options(), CancellationToken.None);

        var summary = Assert.Single(assets);
        Assert.Equal(asset.Id, summary.AssetId);
        Assert.Equal(ProductionAssetStorageStatus.Available, summary.StorageStatus);
        Assert.False(summary.IsSuperseded);
    }

    [Fact]
    public async Task An_asset_recorded_in_the_domain_but_never_uploaded_is_reported_missing()
    {
        var (service, channel, production) = CreateFixture();
        var path = ProductionAssetPathBuilder.Build(channel.Id, production.Id, ProductionAssetKind.Topic);
        production.AddAsset(
            ProductionAssetKind.Topic, path, "application/json", 10, new string('a', 64), null, 1, null, null, DomainTestData.At(3));

        var assets = await service.ListAssetsAsync(production.Id, channel.OwnerUserId, Options(), CancellationToken.None);

        var summary = Assert.Single(assets);
        Assert.Equal(ProductionAssetStorageStatus.Missing, summary.StorageStatus);
    }

    [Fact]
    public async Task An_asset_whose_stored_content_no_longer_matches_its_recorded_checksum_is_reported_corrupt()
    {
        var (service, channel, production) = CreateFixture();
        await AddAndUploadAssetAsync(production, "original content", uploadDifferentContent: true);

        var assets = await service.ListAssetsAsync(production.Id, channel.OwnerUserId, Options(), CancellationToken.None);

        var summary = Assert.Single(assets);
        Assert.Equal(ProductionAssetStorageStatus.ChecksumMismatch, summary.StorageStatus);
    }

    [Fact]
    public async Task A_superseded_asset_version_is_flagged_and_the_replacement_is_not()
    {
        var (service, channel, production) = CreateFixture();
        var v1Path = ProductionAssetPathBuilder.Build(channel.Id, production.Id, ProductionAssetKind.Script, versionNumber: 1);
        var v1 = production.AddAsset(
            ProductionAssetKind.Script, v1Path, "application/json", 10, new string('a', 64), null, 1, null, null, DomainTestData.At(3));
        var v2Path = ProductionAssetPathBuilder.Build(channel.Id, production.Id, ProductionAssetKind.Script, versionNumber: 2);
        production.AddAsset(
            ProductionAssetKind.Script, v2Path, "application/json", 10, new string('b', 64), null, 2, v1.Id, null, DomainTestData.At(4));

        var assets = await service.ListAssetsAsync(production.Id, channel.OwnerUserId, Options(), CancellationToken.None);

        Assert.Equal(2, assets.Count);
        Assert.True(assets.Single(a => a.VersionNumber == 1).IsSuperseded);
        Assert.False(assets.Single(a => a.VersionNumber == 2).IsSuperseded);
        // v1 and v2 must never collide on the same canonical path (DISC-04).
        Assert.NotEqual(v1Path, v2Path);
    }

    [Fact]
    public async Task Downloading_an_asset_for_a_production_owned_by_another_user_is_indistinguishable_from_not_found()
    {
        var (service, _, production) = CreateFixture();
        var asset = await AddAndUploadAssetAsync(production, "content", uploadDifferentContent: false);

        await Assert.ThrowsAsync<ProductionNotFoundException>(() =>
            service.DownloadAsync(production.Id, asset.Id, OtherUserId, Options(), CancellationToken.None));
    }

    [Fact]
    public async Task Downloading_an_asset_id_that_does_not_belong_to_the_production_is_indistinguishable_from_not_found()
    {
        var (service, channel, production) = CreateFixture();

        await Assert.ThrowsAsync<ProductionNotFoundException>(() =>
            service.DownloadAsync(production.Id, Guid.NewGuid(), channel.OwnerUserId, Options(), CancellationToken.None));
    }

    [Fact]
    public async Task Downloading_available_content_succeeds_with_verified_bytes()
    {
        var (service, channel, production) = CreateFixture();
        var asset = await AddAndUploadAssetAsync(production, "hello world", uploadDifferentContent: false);

        var download = await service.DownloadAsync(production.Id, asset.Id, channel.OwnerUserId, Options(), CancellationToken.None);
        try
        {
            Assert.Equal(ProductionAssetDownloadStatus.Success, download.Status);
            using var reader = new StreamReader(download.Content!);
            Assert.Equal("hello world", await reader.ReadToEndAsync());
        }
        finally
        {
            await download.DisposeAsync();
        }
    }

    [Fact]
    public async Task Downloading_missing_content_reports_an_explicit_missing_status_without_leaking_the_storage_path()
    {
        var (service, channel, production) = CreateFixture();
        var path = ProductionAssetPathBuilder.Build(channel.Id, production.Id, ProductionAssetKind.Topic);
        var asset = production.AddAsset(
            ProductionAssetKind.Topic, path, "application/json", 10, new string('a', 64), null, 1, null, null, DomainTestData.At(3));

        var download = await service.DownloadAsync(production.Id, asset.Id, channel.OwnerUserId, Options(), CancellationToken.None);

        Assert.Equal(ProductionAssetDownloadStatus.Missing, download.Status);
        Assert.Null(download.Content);
        Assert.DoesNotContain(path, download.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Downloading_corrupt_content_reports_an_explicit_corrupt_status_without_leaking_the_storage_path()
    {
        var (service, channel, production) = CreateFixture();
        var asset = await AddAndUploadAssetAsync(production, "original", uploadDifferentContent: true);

        var download = await service.DownloadAsync(production.Id, asset.Id, channel.OwnerUserId, Options(), CancellationToken.None);

        Assert.Equal(ProductionAssetDownloadStatus.Corrupt, download.Status);
        Assert.Null(download.Content);
        Assert.DoesNotContain(asset.Uri, download.Detail, StringComparison.Ordinal);
    }

    private (IProductionAssetBrowserService Service, Channel Channel, DomainProduction Production) CreateFixture()
    {
        var channel = DomainTestData.CreateChannel(OwnerUserId);
        var idea = channel.AddIdea(
            "Topic",
            "Angle",
            "Rationale",
            "General audience",
            600,
            ContentIdeaProvenance.Manual("editor"),
            DomainTestData.At(1));
        var production = channel.AcceptIdeaAndCreateProduction(idea.Id, DomainTestData.At(2));

        var channelRepository = new InMemoryChannelRepository();
        channelRepository.Seed(channel);
        var workflowExecutionRepository = new InMemoryWorkflowExecutionRepository(production);

        var service = new ProductionAssetBrowserService(workflowExecutionRepository, channelRepository, _assetStorage);
        return (service, channel, production);
    }

    /// <summary>
    /// Adds a Topic asset to <paramref name="production"/> whose recorded checksum matches
    /// <paramref name="content"/>, then uploads either that same content (so storage agrees with the
    /// recorded checksum) or different content (so storage disagrees, simulating corruption).
    /// </summary>
    private async Task<DomainProductionAsset> AddAndUploadAssetAsync(
        DomainProduction production, string content, bool uploadDifferentContent)
    {
        var path = ProductionAssetPathBuilder.Build(production.ChannelId, production.Id, ProductionAssetKind.Topic);
        var checksum = Sha256Of(content);
        var asset = production.AddAsset(
            ProductionAssetKind.Topic, path, "application/json", content.Length, checksum, null, 1, null, null, DomainTestData.At(3));

        var uploadedContent = uploadDifferentContent ? content + "-tampered" : content;
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(uploadedContent));
        var outcome = await _assetStorage.UploadAsync(
            new AssetUploadRequest { CanonicalPath = path, Content = stream, MediaType = "application/json" },
            Options(),
            CancellationToken.None);
        Assert.True(outcome.IsSuccess, outcome.Failure?.Message);

        return asset;
    }

    private static string Sha256Of(string content) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content)));

    private static ProviderCallOptions Options() => ProviderCallOptions.Create(TimeSpan.FromSeconds(30));
}
