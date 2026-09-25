using AutoCast.Domain.Common;
using AutoCast.Domain.Enums;

namespace AutoCast.Domain.Channels;

public sealed class ProviderConfiguration
{
    private ProviderConfiguration()
    {
        ProviderName = null!;
    }

    internal ProviderConfiguration(Guid channelId, ProviderKind kind, string providerName, DateTimeOffset createdAtUtc)
    {
        Id = Guid.NewGuid();
        ChannelId = channelId;
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind));
        }

        Kind = kind;
        ProviderName = DomainGuard.RequiredText(providerName, nameof(providerName), 128);
        CreatedAtUtc = DomainGuard.Utc(createdAtUtc, nameof(createdAtUtc));
        UpdatedAtUtc = CreatedAtUtc;
        IsEnabled = true;
    }

    public Guid Id { get; private set; }
    public Guid ChannelId { get; private set; }
    public ProviderKind Kind { get; private set; }
    public string ProviderName { get; private set; }
    public bool IsEnabled { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }

    private List<NonSecretProviderSetting> SettingEntries { get; set; } = [];
    private List<KeyVaultSecretReference> SecretReferenceEntries { get; set; } = [];

    public IReadOnlyCollection<NonSecretProviderSetting> NonSecretSettings => SettingEntries.AsReadOnly();
    public IReadOnlyCollection<KeyVaultSecretReference> KeyVaultSecretReferences => SecretReferenceEntries.AsReadOnly();

    internal void SetNonSecretSetting(string key, string value, DateTimeOffset changedAtUtc)
    {
        var timestamp = EnsureTouchable(changedAtUtc);
        var settingKey = NonSecretProviderSetting.ValidateKey(key);
        var settingValue = DomainGuard.RequiredText(value, nameof(value), 2048);
        var existing = SettingEntries.SingleOrDefault(
            setting => string.Equals(setting.Key, settingKey, StringComparison.OrdinalIgnoreCase));
        if (existing is null)
        {
            SettingEntries.Add(new NonSecretProviderSetting(Id, settingKey, settingValue));
        }
        else
        {
            existing.UpdateValue(settingValue);
        }

        Touch(timestamp);
    }

    internal void SetKeyVaultSecretReference(string key, string secretName, DateTimeOffset changedAtUtc)
    {
        var timestamp = EnsureTouchable(changedAtUtc);
        var referenceKey = DomainGuard.RequiredText(key, nameof(key), 128);
        var value = DomainGuard.RequiredText(secretName, nameof(secretName), 128);
        if (value.Contains('/') || value.Contains('\\') || value.Contains('?'))
        {
            throw new ArgumentException("A Key Vault secret name must not contain a path or query.", nameof(secretName));
        }

        var existing = SecretReferenceEntries.SingleOrDefault(
            reference => string.Equals(reference.Key, referenceKey, StringComparison.OrdinalIgnoreCase));
        if (existing is null)
        {
            SecretReferenceEntries.Add(new KeyVaultSecretReference(Id, referenceKey, value));
        }
        else
        {
            existing.UpdateSecretName(value);
        }

        Touch(timestamp);
    }

    internal void SetEnabled(bool isEnabled, DateTimeOffset changedAtUtc)
    {
        var timestamp = EnsureTouchable(changedAtUtc);
        IsEnabled = isEnabled;
        Touch(timestamp);
    }

    private DateTimeOffset EnsureTouchable(DateTimeOffset changedAtUtc)
    {
        var timestamp = DomainGuard.Utc(changedAtUtc, nameof(changedAtUtc));
        if (timestamp < UpdatedAtUtc)
        {
            throw new ArgumentException("The update timestamp cannot precede the previous update.", nameof(changedAtUtc));
        }

        return timestamp;
    }

    private void Touch(DateTimeOffset changedAtUtc)
    {
        UpdatedAtUtc = EnsureTouchable(changedAtUtc);
    }
}

public sealed class NonSecretProviderSetting
{
    private NonSecretProviderSetting()
    {
        Key = null!;
        Value = null!;
    }

    internal NonSecretProviderSetting(Guid providerConfigurationId, string key, string value)
    {
        Id = Guid.NewGuid();
        ProviderConfigurationId = providerConfigurationId;
        Key = ValidateKey(key);
        Value = DomainGuard.RequiredText(value, nameof(value), 2048);
    }

    public Guid Id { get; private set; }
    public Guid ProviderConfigurationId { get; private set; }
    public string Key { get; private set; }
    public string Value { get; private set; }

    internal void UpdateValue(string value)
    {
        Value = DomainGuard.RequiredText(value, nameof(value), 2048);
    }

    internal static string ValidateKey(string key)
    {
        var value = DomainGuard.RequiredText(key, nameof(key), 128);
        var normalized = new string(value
            .Where(char.IsLetterOrDigit)
            .Select(char.ToLowerInvariant)
            .ToArray());
        if (normalized.Contains("apikey", StringComparison.Ordinal) ||
            normalized.Contains("accesskey", StringComparison.Ordinal) ||
            normalized.Contains("secret", StringComparison.Ordinal) ||
            normalized.Contains("password", StringComparison.Ordinal) ||
            normalized.Contains("credential", StringComparison.Ordinal) ||
            normalized.Contains("connectionstring", StringComparison.Ordinal) ||
            normalized.Contains("accesstoken", StringComparison.Ordinal) ||
            normalized.Contains("refreshtoken", StringComparison.Ordinal) ||
            normalized.Contains("idtoken", StringComparison.Ordinal) ||
            normalized.Contains("clientsecret", StringComparison.Ordinal) ||
            normalized.Contains("privatekey", StringComparison.Ordinal) ||
            normalized.Contains("authorizationheader", StringComparison.Ordinal) ||
            normalized.Contains("bearertoken", StringComparison.Ordinal))
        {
            throw new ArgumentException("Secret values must be stored in Key Vault, not provider settings.", nameof(key));
        }

        return value;
    }
}

public sealed class KeyVaultSecretReference
{
    private KeyVaultSecretReference()
    {
        Key = null!;
        SecretName = null!;
    }

    internal KeyVaultSecretReference(Guid providerConfigurationId, string key, string secretName)
    {
        Id = Guid.NewGuid();
        ProviderConfigurationId = providerConfigurationId;
        Key = DomainGuard.RequiredText(key, nameof(key), 128);
        SecretName = DomainGuard.RequiredText(secretName, nameof(secretName), 128);
    }

    public Guid Id { get; private set; }
    public Guid ProviderConfigurationId { get; private set; }
    public string Key { get; private set; }
    public string SecretName { get; private set; }

    internal void UpdateSecretName(string secretName)
    {
        SecretName = DomainGuard.RequiredText(secretName, nameof(secretName), 128);
    }
}
