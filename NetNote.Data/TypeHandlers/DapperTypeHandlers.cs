using System.Data;
using Dapper;
using NetNote.Core.Models;

namespace NetNote.Data.TypeHandlers;

public static class DapperTypeHandlers
{
    private static int _registered;

    public static void Register()
    {
        // Run only once, even if called multiple times (e.g. in tests)
        if (Interlocked.Exchange(ref _registered, 1) == 1)
            return;

        // Map snake_case columns (parent_id) to PascalCase names (ParentId)
        DefaultTypeMap.MatchNamesWithUnderscores = true;

        // Remove Dapper's built-in mappings, otherwise our handlers are ignored
        SqlMapper.RemoveTypeMap(typeof(Guid));
        SqlMapper.RemoveTypeMap(typeof(Guid?));
        SqlMapper.RemoveTypeMap(typeof(DateTimeOffset));
        SqlMapper.RemoveTypeMap(typeof(DateTimeOffset?));

        // Handlers for value types also cover their nullable versions (Guid?, DateTimeOffset?)
        SqlMapper.AddTypeHandler(new GuidHandler());
        SqlMapper.AddTypeHandler(new DateTimeOffsetHandler());
        SqlMapper.AddTypeHandler(new BlockPropsHandler());
    }

    /// <summary>BlockProps stored as TEXT (a JSON object).</summary>
    private sealed class BlockPropsHandler : SqlMapper.TypeHandler<BlockProps>
    {
        public override void SetValue(IDbDataParameter parameter, BlockProps? value)
        {
            parameter.DbType = DbType.String;
            parameter.Value = BlockPropsJson.Serialize(value ?? BlockProps.Empty);
        }

        public override BlockProps Parse(object value) => BlockPropsJson.Deserialize(value as string);
    }

    /// <summary>Guid stored as TEXT ("0193a1b2-...").</summary>
    private sealed class GuidHandler : SqlMapper.TypeHandler<Guid>
    {
        public override void SetValue(IDbDataParameter parameter, Guid value)
        {
            parameter.DbType = DbType.String;
            parameter.Value = value.ToString("D");
        }

        public override Guid Parse(object value) => value switch
        {
            string s => Guid.Parse(s),
            byte[] bytes => new Guid(bytes),
            _ => throw new DataException($"Cannot convert {value.GetType()} to Guid.")
        };
    }

    /// <summary>DateTimeOffset stored as INTEGER (Unix milliseconds, UTC).</summary>
    private sealed class DateTimeOffsetHandler : SqlMapper.TypeHandler<DateTimeOffset>
    {
        public override void SetValue(IDbDataParameter parameter, DateTimeOffset value)
        {
            parameter.DbType = DbType.Int64;
            parameter.Value = value.ToUnixTimeMilliseconds();
        }

        public override DateTimeOffset Parse(object value) =>
            DateTimeOffset.FromUnixTimeMilliseconds(Convert.ToInt64(value));
    }
}