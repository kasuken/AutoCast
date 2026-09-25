namespace AutoCast.Infrastructure.Configuration;

/// <summary>
/// Configuration for the PostgreSQL database used by AutoCast.
/// </summary>
public sealed class DatabaseOptions
{
    /// <summary>
    /// Gets the key used to load the connection string from configuration.
    /// </summary>
    public const string ConnectionStringName = "AutoCast";

    /// <summary>
    /// Gets the fully-qualified configuration key for the database connection string.
    /// </summary>
    public const string ConnectionStringConfigurationKey = "ConnectionStrings:AutoCast";

    /// <summary>
    /// Gets or sets the PostgreSQL connection string.
    /// </summary>
    public string? ConnectionString { get; set; }
}
