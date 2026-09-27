using AutoCast.Domain.Enums;
using AutoCast.Providers.Storage;
using AutoCast.Tests.Domain;

namespace AutoCast.Tests.Providers;

public sealed class ProductionAssetPathBuilderTests
{
    private static readonly Guid ChannelId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid ProductionId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Theory]
    [InlineData(ProductionAssetKind.Topic, "topic.json")]
    [InlineData(ProductionAssetKind.Research, "research.json")]
    [InlineData(ProductionAssetKind.Script, "script.json")]
    [InlineData(ProductionAssetKind.Narration, "narration.mp3")]
    [InlineData(ProductionAssetKind.FinalVideo, "video.mp4")]
    [InlineData(ProductionAssetKind.Thumbnail, "thumbnail.png")]
    [InlineData(ProductionAssetKind.Captions, "captions.srt")]
    [InlineData(ProductionAssetKind.PublicationMetadata, "metadata.json")]
    public void Builds_the_exact_canonical_filename_named_by_agents_md_for_the_first_version(
        ProductionAssetKind kind, string expectedFileName)
    {
        var path = ProductionAssetPathBuilder.Build(ChannelId, ProductionId, kind);

        Assert.Equal(
            $"channels/{ChannelId:D}/productions/{ProductionId:D}/{expectedFileName}",
            path);
    }

    [Fact]
    public void Scene_clips_are_keyed_by_scene_id_under_a_scenes_prefix()
    {
        var sceneId = Guid.Parse("33333333-3333-3333-3333-333333333333");

        var path = ProductionAssetPathBuilder.Build(ChannelId, ProductionId, ProductionAssetKind.SceneClip, sceneId: sceneId);

        Assert.Equal(
            $"channels/{ChannelId:D}/productions/{ProductionId:D}/scenes/{sceneId:D}.mp4",
            path);
    }

    [Fact]
    public void Scene_clips_require_a_non_empty_scene_id()
    {
        Assert.Throws<ArgumentException>(() =>
            ProductionAssetPathBuilder.Build(ChannelId, ProductionId, ProductionAssetKind.SceneClip));
        Assert.Throws<ArgumentException>(() =>
            ProductionAssetPathBuilder.Build(ChannelId, ProductionId, ProductionAssetKind.SceneClip, sceneId: Guid.Empty));
    }

    [Fact]
    public void Non_scene_clip_kinds_reject_a_scene_id()
    {
        Assert.Throws<ArgumentException>(() =>
            ProductionAssetPathBuilder.Build(ChannelId, ProductionId, ProductionAssetKind.Script, sceneId: Guid.NewGuid()));
    }

    [Fact]
    public void Other_kind_has_no_fixed_filename_and_is_rejected_by_build()
    {
        Assert.Throws<ArgumentException>(() =>
            ProductionAssetPathBuilder.Build(ChannelId, ProductionId, ProductionAssetKind.Other));
    }

    [Fact]
    public void Other_kind_uses_the_dedicated_overload_with_a_validated_file_name()
    {
        var path = ProductionAssetPathBuilder.BuildOtherPath(ChannelId, ProductionId, "notes.txt");

        Assert.Equal($"channels/{ChannelId:D}/productions/{ProductionId:D}/notes.txt", path);
    }

    [Theory]
    [InlineData("../escape.txt")]
    [InlineData("nested/../../escape.txt")]
    [InlineData("nested\\escape.txt")]
    [InlineData("a?b.txt")]
    [InlineData("a#b.txt")]
    [InlineData("")]
    [InlineData("   ")]
    public void Other_kind_rejects_a_traversal_or_reserved_character_file_name(string maliciousFileName)
    {
        Assert.Throws<ArgumentException>(() =>
            ProductionAssetPathBuilder.BuildOtherPath(ChannelId, ProductionId, maliciousFileName));
    }

    [Fact]
    public void Empty_channel_or_production_ids_are_rejected()
    {
        Assert.Throws<ArgumentException>(() =>
            ProductionAssetPathBuilder.Build(Guid.Empty, ProductionId, ProductionAssetKind.Topic));
        Assert.Throws<ArgumentException>(() =>
            ProductionAssetPathBuilder.Build(ChannelId, Guid.Empty, ProductionAssetKind.Topic));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Non_positive_version_numbers_are_rejected(int versionNumber)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ProductionAssetPathBuilder.Build(ChannelId, ProductionId, ProductionAssetKind.Script, versionNumber));
    }

    [Fact]
    public void The_first_version_uses_the_bare_canonical_filename_and_later_versions_use_a_distinct_versions_key()
    {
        var v1 = ProductionAssetPathBuilder.Build(ChannelId, ProductionId, ProductionAssetKind.Script, versionNumber: 1);
        var v2 = ProductionAssetPathBuilder.Build(ChannelId, ProductionId, ProductionAssetKind.Script, versionNumber: 2);
        var v3 = ProductionAssetPathBuilder.Build(ChannelId, ProductionId, ProductionAssetKind.Script, versionNumber: 3);

        Assert.Equal($"channels/{ChannelId:D}/productions/{ProductionId:D}/script.json", v1);
        Assert.Equal($"channels/{ChannelId:D}/productions/{ProductionId:D}/versions/script.v2.json", v2);
        Assert.Equal($"channels/{ChannelId:D}/productions/{ProductionId:D}/versions/script.v3.json", v3);

        // DISC-04: a superseded version is an additional key, never overwriting an earlier one.
        Assert.NotEqual(v1, v2);
        Assert.NotEqual(v2, v3);
        Assert.NotEqual(v1, v3);
    }

    [Fact]
    public void Later_scene_clip_versions_are_also_distinct_keys()
    {
        var sceneId = Guid.Parse("44444444-4444-4444-4444-444444444444");

        var v1 = ProductionAssetPathBuilder.Build(ChannelId, ProductionId, ProductionAssetKind.SceneClip, versionNumber: 1, sceneId: sceneId);
        var v2 = ProductionAssetPathBuilder.Build(ChannelId, ProductionId, ProductionAssetKind.SceneClip, versionNumber: 2, sceneId: sceneId);

        Assert.Equal($"channels/{ChannelId:D}/productions/{ProductionId:D}/scenes/{sceneId:D}.mp4", v1);
        Assert.Equal($"channels/{ChannelId:D}/productions/{ProductionId:D}/versions/scenes/{sceneId:D}.v2.mp4", v2);
        Assert.NotEqual(v1, v2);
    }

    [Fact]
    public void Different_productions_and_channels_never_collide()
    {
        var otherChannelId = Guid.Parse("55555555-5555-5555-5555-555555555555");
        var otherProductionId = Guid.Parse("66666666-6666-6666-6666-666666666666");

        var path = ProductionAssetPathBuilder.Build(ChannelId, ProductionId, ProductionAssetKind.Topic);
        var otherChannelPath = ProductionAssetPathBuilder.Build(otherChannelId, ProductionId, ProductionAssetKind.Topic);
        var otherProductionPath = ProductionAssetPathBuilder.Build(ChannelId, otherProductionId, ProductionAssetKind.Topic);

        Assert.NotEqual(path, otherChannelPath);
        Assert.NotEqual(path, otherProductionPath);
        Assert.DoesNotContain(ProductionId.ToString("D"), otherProductionPath, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(ProductionAssetKind.Topic)]
    [InlineData(ProductionAssetKind.Research)]
    [InlineData(ProductionAssetKind.Script)]
    [InlineData(ProductionAssetKind.Narration)]
    [InlineData(ProductionAssetKind.FinalVideo)]
    [InlineData(ProductionAssetKind.Thumbnail)]
    [InlineData(ProductionAssetKind.Captions)]
    [InlineData(ProductionAssetKind.PublicationMetadata)]
    public void Generated_paths_never_start_with_a_leading_slash_and_never_contain_traversal_or_reserved_characters(
        ProductionAssetKind kind)
    {
        var path = ProductionAssetPathBuilder.Build(ChannelId, ProductionId, kind, versionNumber: 2);

        Assert.False(path.StartsWith('/'));
        Assert.DoesNotContain("..", path, StringComparison.Ordinal);
        Assert.DoesNotContain('?', path);
        Assert.DoesNotContain('#', path);
        Assert.DoesNotContain('\\', path);
    }

    [Theory]
    [InlineData(ProductionAssetKind.Topic)]
    [InlineData(ProductionAssetKind.Research)]
    [InlineData(ProductionAssetKind.Script)]
    [InlineData(ProductionAssetKind.Narration)]
    [InlineData(ProductionAssetKind.FinalVideo)]
    [InlineData(ProductionAssetKind.Thumbnail)]
    [InlineData(ProductionAssetKind.Captions)]
    [InlineData(ProductionAssetKind.PublicationMetadata)]
    public void Generated_paths_are_accepted_by_production_asset_uri_validation(ProductionAssetKind kind)
    {
        var channel = DomainTestData.CreateChannel();
        var idea = channel.AddIdea(
            "Topic",
            "Angle",
            "Rationale",
            "General audience",
            600,
            AutoCast.Domain.Channels.ContentIdeaProvenance.Manual("editor"),
            DomainTestData.At(1));
        var production = channel.AcceptIdeaAndCreateProduction(idea.Id, DomainTestData.At(2));
        var path = ProductionAssetPathBuilder.Build(channel.Id, production.Id, kind, versionNumber: 3);

        // ProductionAsset's own constructor is the authoritative validation this path shape must
        // satisfy (no credentials/query/fragment, no traversal, absolute http(s) or safe relative);
        // constructing one with the generated path must never throw.
        var asset = production.AddAsset(
            kind,
            path,
            "application/octet-stream",
            1,
            new string('a', 64),
            null,
            3,
            null,
            null,
            DomainTestData.At(3));

        Assert.Equal(path, asset.Uri);
    }
}
