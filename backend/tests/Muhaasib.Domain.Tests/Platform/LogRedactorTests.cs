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
}
