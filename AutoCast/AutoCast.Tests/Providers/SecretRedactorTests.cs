using AutoCast.Providers.Common;

namespace AutoCast.Tests.Providers;

/// <summary>
/// Unit tests for <see cref="SecretRedactor"/>, the shared utility <see cref="ProviderFailure.Create"/>
/// routes every failure message through (TASK-OBS-06). These drive the redactor directly against the
/// well-known credential shapes it must catch, independent of any specific provider adapter; the
/// per-adapter regression suite in <c>ProviderCredentialRedactionTests</c> proves the same guarantee
/// holds end-to-end for each real adapter's error paths.
/// </summary>
public sealed class SecretRedactorTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Redact_returns_empty_for_null_or_empty_input(string? input)
    {
        Assert.Equal(string.Empty, SecretRedactor.Redact(input));
    }

    [Fact]
    public void Redact_leaves_ordinary_text_unchanged()
    {
        const string text = "Azure OpenAI rejected the call with HTTP 400: topic is required.";

        Assert.Equal(text, SecretRedactor.Redact(text));
    }

    [Fact]
    public void Redact_strips_an_azure_storage_connection_string_account_key()
    {
        const string text =
            "DefaultEndpointsProtocol=https;AccountName=autocaststore;" +
            "AccountKey=abcd1234EXAMPLEFAKEKEY==;EndpointSuffix=core.windows.net";

        var redacted = SecretRedactor.Redact(text);

        Assert.DoesNotContain("abcd1234EXAMPLEFAKEKEY", redacted, StringComparison.Ordinal);
        Assert.Contains("AccountKey=[REDACTED]", redacted, StringComparison.Ordinal);
        Assert.Contains("AccountName=autocaststore", redacted, StringComparison.Ordinal);
    }

    [Fact]
    public void Redact_strips_a_shared_access_signature_segment()
    {
        const string text = "Endpoint=sb://ns.servicebus.windows.net/;SharedAccessSignature=SharedAccessSignature sr=...&sig=FAKEsigVALUE123";

        var redacted = SecretRedactor.Redact(text);

        Assert.DoesNotContain("FAKEsigVALUE123", redacted, StringComparison.Ordinal);
    }

    [Fact]
    public void Redact_strips_an_authorization_bearer_token()
    {
        const string text = "Rejected request with header Authorization: Bearer sk-fakeSecretToken1234567890";

        var redacted = SecretRedactor.Redact(text);

        Assert.DoesNotContain("sk-fakeSecretToken1234567890", redacted, StringComparison.Ordinal);
        Assert.Contains("Bearer [REDACTED]", redacted, StringComparison.Ordinal);
    }

    [Fact]
    public void Redact_strips_a_key_value_api_key_field()
    {
        const string text = "invalid api-key=sk-fakeSecretToken1234567890 supplied";

        var redacted = SecretRedactor.Redact(text);

        Assert.DoesNotContain("sk-fakeSecretToken1234567890", redacted, StringComparison.Ordinal);
    }

    [Fact]
    public void Redact_strips_a_json_quoted_secret_field()
    {
        const string text = "{\"error\":{\"message\":\"invalid\"},\"apiKey\":\"sk-fakeSecretToken1234567890\"}";

        var redacted = SecretRedactor.Redact(text);

        Assert.DoesNotContain("sk-fakeSecretToken1234567890", redacted, StringComparison.Ordinal);
        Assert.Contains("\"apiKey\":\"[REDACTED]\"", redacted, StringComparison.Ordinal);
    }

    [Fact]
    public void Redact_strips_a_sas_signature_query_parameter()
    {
        const string text = "https://store.blob.core.windows.net/c/b?sv=2021-01-01&sr=b&sig=FAKEsigVALUE123abc&se=2030-01-01";

        var redacted = SecretRedactor.Redact(text);

        Assert.DoesNotContain("FAKEsigVALUE123abc", redacted, StringComparison.Ordinal);
        Assert.Contains("sig=[REDACTED]", redacted, StringComparison.Ordinal);
    }

    [Fact]
    public void RedactKnownSecrets_removes_every_exact_occurrence_of_a_known_secret_regardless_of_shape()
    {
        const string fakeSecret = "sk-FAKE-not-a-real-secret-9f8e7d6c5b4a";
        var text = $"The upstream service reported: invalid credential '{fakeSecret}' was supplied twice: {fakeSecret}.";

        var redacted = SecretRedactor.RedactKnownSecrets(text, fakeSecret);

        Assert.DoesNotContain(fakeSecret, redacted, StringComparison.Ordinal);
        Assert.Contains(SecretRedactor.RedactedPlaceholder, redacted, StringComparison.Ordinal);
    }

    [Fact]
    public void RedactKnownSecrets_ignores_null_and_blank_secret_values()
    {
        const string text = "Nothing sensitive here.";

        var redacted = SecretRedactor.RedactKnownSecrets(text, null, "", "   ");

        Assert.Equal(text, redacted);
    }

    [Fact]
    public void RedactKnownSecrets_treats_null_text_as_empty()
    {
        Assert.Equal(string.Empty, SecretRedactor.RedactKnownSecrets(null, "some-secret"));
    }
}
