using System.Data;
using System.Data.Common;

namespace MomentumGroves.Data;

/// <summary>
/// Provides parameter binding for commands from either database provider.
/// </summary>
public static class DatabaseParameters
{
    /// <summary>
    /// Adds a command parameter and converts null to a database null, using an explicit type when supplied.
    /// </summary>
    /// <param name="command">The database command that receives the parameter.</param>
    /// <param name="name">The SQL parameter name.</param>
    /// <param name="value">The value to bind, or null for a database null.</param>
    /// <param name="type">The database type to assign to the parameter.</param>
    public static void AddParameter(this DbCommand command, string name, object? value, DbType? type = null)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        if (type.HasValue)
        {
            parameter.DbType = type.Value;
        }
        parameter.Value = value ?? DBNull.Value;
        command.Parameters.Add(parameter);
    }
}
