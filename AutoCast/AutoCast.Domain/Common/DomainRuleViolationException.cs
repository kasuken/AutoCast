namespace AutoCast.Domain.Common;

public sealed class DomainRuleViolationException(string message) : InvalidOperationException(message);
