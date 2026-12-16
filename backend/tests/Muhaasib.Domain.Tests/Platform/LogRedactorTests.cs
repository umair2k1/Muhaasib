using FluentAssertions;
using Muhaasib.Domain.Platform;

namespace Muhaasib.Domain.Tests.Platform;

public class LogRedactorTests
{
    [Fact]
    public void RedactText_ScrubsBearerJwtAndKeyValues()
    {
        const string jwt = "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.dozjgNryP4J3jVmNHl0w5N_XgL0n3I9PlFUP0THsR8U";
        var raw = $"Authorization: Bearer supersecret123 password=MySecretPassword! token={jwt}";

        var redacted = LogRedactor.RedactText(raw);

        redacted.Should().NotContain("supersecret123");
        redacted.Should().NotContain("MySecretPassword!");
        redacted.Should().NotContain(jwt);
        redacted.Should().Contain(LogRedactor.RedactedValue);
    }

    [Fact]
    public void RedactText_ScrubsQuotedJsonCredentialKeysAndAliases()
    {
        const string raw = "{\"password\":\"SecretPass123!\",\"jwt\":\"myjwt\",\"pin\":\"9988\",\"cookie\":\"session=abc\"}";

        var redacted = LogRedactor.RedactText(raw);

        redacted.Should().NotContain("SecretPass123!");
        redacted.Should().NotContain("myjwt");
        redacted.Should().NotContain("9988");
        redacted.Should().NotContain("session=abc");
        redacted.Should().Contain("\"password\":\"[REDACTED]\"");
        redacted.Should().Contain("\"jwt\":\"[REDACTED]\"");
        redacted.Should().Contain("\"pin\":\"[REDACTED]\"");
    }

    [Fact]
    public void RedactText_HandlesEscapedQuotesInsideQuotedCredentialValues()
    {
        const string message = "{\"password\":\"sec\\\"ret\\\\tail\",\"ok\":\"keep\"}";
        const string stackTrace = "at Auth.Run() token='abc\\'def\\'ghi' line=42";

        var redactedMessage = LogRedactor.RedactText(message);
        var redactedStack = LogRedactor.RedactText(stackTrace);

        redactedMessage.Should().NotContain("sec");
        redactedMessage.Should().NotContain("tail");
        redactedMessage.Should().Contain("\"password\":\"[REDACTED]\"");
        redactedMessage.Should().Contain("\"ok\":\"keep\"");

        redactedStack.Should().NotContain("abc");
        redactedStack.Should().NotContain("def");
        redactedStack.Should().NotContain("ghi");
        redactedStack.Should().Contain("token=[REDACTED]");
        redactedStack.Should().Contain("line=42");
    }

    [Fact]
    public void RedactText_RedactsUnterminatedQuotedCredentialsCompletely_AndIsIdempotent()
    {
        const string unclosedDouble = "token=\"alpha bravo charlie";
        const string unclosedSingle = "password='sec\\'ret bravo charlie";

        var r1 = LogRedactor.RedactText(unclosedDouble);
        var r2 = LogRedactor.RedactText(unclosedSingle);

        r1.Should().Be("token=[REDACTED]");
        r2.Should().Be("password=[REDACTED]");

        const string repeated = "token=abc end {\"password\":\"sec\"} Authorization: Bearer xyz123456";
        var once = LogRedactor.RedactText(repeated);
        var twice = LogRedactor.RedactText(once);

        once.Should().Be("token=[REDACTED] end {\"password\":\"[REDACTED]\"} Authorization:[REDACTED] [REDACTED]");
        twice.Should().Be(once);
    }

    [Fact]
    public void RedactJson_RedactsSensitiveKeysNestedAndRemovesNullChars()
    {
        const string json = "{\"user\":\"alice\",\"password\":\"hunter2\",\"nested\":{\"refreshToken\":\"rt_12345\",\"note\":\"ok\\u0000text\"}}";

        var redacted = LogRedactor.RedactJson(json);

        redacted.Should().NotBeNull();
        redacted.Should().Contain("\"user\":\"alice\"");
        redacted.Should().NotContain("hunter2");
        redacted.Should().NotContain("rt_12345");
        redacted.Should().Contain("[REDACTED]");
        redacted.Should().Contain("oktext");
    }

    [Fact]
    public void RedactJson_MalformedInput_ReturnsNullWithoutThrowing()
    {
        LogRedactor.RedactJson("{broken json").Should().BeNull();
    }

    [Fact]
    public void RedactText_And_RedactJson_ScrubEncryptionKeysRecoveryPassphrasesPemAndDbUriPasswords()
    {
        const string pem = "-----BEGIN PRIVATE KEY-----\nMIIEvQIBADANBgkqhkiG9w0BAQEFAASCBKcwggSjAgEAAoIBAQ==\n-----END PRIVATE KEY-----";
        var rawText =
            $"masterKey=mk-secret-32byte recoveryPassphrase=\"OwnerRecovery#2026!\" " +
            $"postgres://storeos:pg_super_secret@db.internal:5432/muhaasib " +
            $"accessKey=minio_secret_access {pem}";

        var redactedText = LogRedactor.RedactText(rawText);

        redactedText.Should().NotContain("mk-secret-32byte");
        redactedText.Should().NotContain("OwnerRecovery#2026!");
        redactedText.Should().NotContain("pg_super_secret");
        redactedText.Should().NotContain("minio_secret_access");
        redactedText.Should().NotContain("MIIEvQIBADAN");
        redactedText.Should().Contain("postgres://storeos:[REDACTED]@db.internal:5432/muhaasib");

        const string rawJson =
            "{\"keyVersion\":1,\"dek\":\"raw-dek-bytes\",\"kek\":\"raw-kek-bytes\"," +
            "\"recoveryCode\":\"ABCD-EFGH-1234\",\"wrappedKey\":\"ciphertext\",\"fingerprint\":\"A1B2C3D4\"}";
        var redactedJson = LogRedactor.RedactJson(rawJson);

        redactedJson.Should().NotBeNull();
        redactedJson.Should().Contain("\"keyVersion\":1");
        redactedJson.Should().Contain("\"fingerprint\":\"A1B2C3D4\"");
        redactedJson.Should().NotContain("raw-dek-bytes");
        redactedJson.Should().NotContain("raw-kek-bytes");
        redactedJson.Should().NotContain("ABCD-EFGH-1234");
        redactedJson.Should().NotContain("ciphertext");
    }

    [Fact]
    public void RedactText_ScrubsUnquotedMultiwordPassphrases_AndHandlesRepeatedUnmatchedPemHeadersInLinearTime()
    {
        const string multiword =
            "recoveryPassphrase=alpha bravo charlie delta, safeField=keptValue; " +
            "replacementRecoveryPassphrase=one two three four nextKey=ok " +
            "seedPhrase=apple banana cherry";

        var redacted = LogRedactor.RedactText(multiword);

        redacted.Should().Contain("recoveryPassphrase=[REDACTED], safeField=keptValue");
        redacted.Should().Contain("replacementRecoveryPassphrase=[REDACTED] nextKey=ok");
        redacted.Should().Contain("seedPhrase=[REDACTED]");
        redacted.Should().NotContain("bravo");
        redacted.Should().NotContain("charlie");
        redacted.Should().NotContain("delta");
        redacted.Should().NotContain("banana");
        redacted.Should().NotContain("cherry");

        // Regression check against quadratic backtracking on unmatched PEM headers & long whitespace runs
        var repeatedHeaders = string.Concat(Enumerable.Repeat("-----BEGIN PRIVATE KEY-----\nabc\n", 2000));
        var longWhitespace = "recoveryPassphrase=alpha" + new string(' ', 20000) + "bravo, safeKey=kept";
        const string spaceBeforeQuote = "recoveryPassphrase= \"Quoted Secret!\" safeTail=ok";
        const string adjacentJson = "recoveryPassphrase=alpha {\"password\":\"SecretValue123!\"}";
        const string adjacentParen = "recoveryPassphrase=alpha (password=\"Paren Secret innocent=1\")";
        const string innerCloseParen = "recoveryPassphrase=CorrectHorse)BatteryStaple2026 (password=\"Secret2\")";
        const string wrappedParen = "(recoveryPassphrase=one two)";
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var pemOut = LogRedactor.RedactText(repeatedHeaders);
        var wsOut = LogRedactor.RedactText(longWhitespace);
        var quotedOut = LogRedactor.RedactText(spaceBeforeQuote);
        var adjOut = LogRedactor.RedactText(adjacentJson);
        var parenOut = LogRedactor.RedactText(adjacentParen);
        var innerParenOut = LogRedactor.RedactText(innerCloseParen);
        var wrappedParenOut = LogRedactor.RedactText(wrappedParen);
        sw.Stop();

        pemOut.Should().Contain("-----BEGIN PRIVATE KEY-----");
        wsOut.Should().Be("recoveryPassphrase=[REDACTED], safeKey=kept");
        quotedOut.Should().NotContain("Quoted Secret!");
        quotedOut.Should().Contain("safeTail=ok");
        adjOut.Should().Be("recoveryPassphrase=[REDACTED] {\"password\":\"[REDACTED]\"}");
        parenOut.Should().Be("recoveryPassphrase=[REDACTED] (password=[REDACTED])");
        innerParenOut.Should().Be("recoveryPassphrase=[REDACTED] (password=[REDACTED])");
        wrappedParenOut.Should().Be("(recoveryPassphrase=[REDACTED])");
        sw.ElapsedMilliseconds.Should().BeLessThan(1000);
    }
}
