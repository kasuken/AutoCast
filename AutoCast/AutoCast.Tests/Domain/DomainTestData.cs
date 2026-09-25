using AutoCast.Domain.Channels;
using AutoCast.Domain.Common;

namespace AutoCast.Tests.Domain;

internal static class DomainTestData
{
    public static Channel CreateChannel(string ownerUserId = "test-user", DateTimeOffset? createdAtUtc = null) =>
        Channel.Create(
            ownerUserId,
            CreateProfileSettings(),
            CreateStrategySettings(),
            createdAtUtc ?? At(0));

    public static ChannelStrategySettings CreateStrategySettings(string styleGuidance = "Clear and engaging") =>
        new(
            ["science"],
            ["misinformation"],
            ["Cite factual claims"],
            ["https://example.org"],
            ["Publish helpful explainers"],
            styleGuidance);

    public static ChannelProfileSettings CreateProfileSettings(string channelName = "Science Explained") =>
        new(
            channelName,
            "Everyday science",
            "Curious general audiences",
            "en",
            "Clear and engaging",
            10,
            3,
            new TimeOnly(18, 0),
            TimeZoneId.From("America/Los_Angeles"),
            ["Explainer"],
            "Clean, high-contrast diagrams",
            "Subscribe for more",
            ["Prefer primary sources"],
            AutoCast.Domain.Enums.ApprovalMode.ReviewMode);

    public static DateTimeOffset At(int minute) =>
        new DateTimeOffset(2026, 9, 25, 12, 0, 0, TimeSpan.Zero).AddMinutes(minute);
}
