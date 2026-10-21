namespace BistQuant.Domain.Entities;

// UTC ticks are comparable by both SQLite and SQL Server.
public class ExecutionLease
{
    public string Name { get; set; } = string.Empty;
    public string Owner { get; set; } = string.Empty;
    public long ExpiresAtTicks { get; set; }
}
