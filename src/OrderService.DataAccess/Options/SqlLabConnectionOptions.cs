namespace OrderService.DataAccess.Options;

public sealed class SqlLabConnectionOptions
{
    public string ConnectionString { get; set; } =
        "Server=localhost;Database=master;Trusted_Connection=True;";

    public string TargetDatabase { get; set; } = "ShopLabDb";

    public string? ScriptsDirectory { get; set; }
}
