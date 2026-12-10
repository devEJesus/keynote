using System.Data;
using System.Data.Common;
using Dapper;
using NetNote.Core.Enums;
using NetNote.Core.Models;
using NetNote.Data.TypeHandlers;

// Dapper.AOT: generate all Dapper code in this assembly at compile time (no runtime code generation,
// so it works with NativeAOT). Type handlers are declared here, once, instead of registered at runtime.
[module: DapperAot]
[module: TypeHandler(typeof(Guid), typeof(GuidHandler))]
[module: TypeHandler(typeof(DateTimeOffset), typeof(DateTimeOffsetHandler))]
[module: TypeHandler(typeof(BlockType), typeof(BlockTypeHandler))]
[module: TypeHandler(typeof(BlockProps), typeof(BlockPropsHandler))]

namespace NetNote.Data.TypeHandlers;

// Handlers must be public or internal, concrete, stateless, with a parameterless constructor:
// the generated code creates them itself.

/// <summary>Guid stored as TEXT ("0193a1b2-...").</summary>
internal sealed class GuidHandler : DbValueHandler<Guid>
{
    protected override void Configure(DbParameter parameter) => parameter.DbType = DbType.String;

    protected override void SetValueCore(DbParameter parameter, Guid value) => parameter.Value = value.ToString("D");

    protected override Guid Parse(object? value) => value switch
    {
        string s => Guid.Parse(s),
        byte[] bytes => new Guid(bytes),
        _ => throw new DataException($"Cannot convert {value?.GetType().Name ?? "null"} to Guid.")
    };
}

/// <summary>DateTimeOffset stored as INTEGER (Unix milliseconds, UTC).</summary>
internal sealed class DateTimeOffsetHandler : DbValueHandler<DateTimeOffset>
{
    protected override void Configure(DbParameter parameter) => parameter.DbType = DbType.Int64;

    protected override void SetValueCore(DbParameter parameter, DateTimeOffset value) =>
        parameter.Value = value.ToUnixTimeMilliseconds();

    protected override DateTimeOffset Parse(object? value) =>
        DateTimeOffset.FromUnixTimeMilliseconds(Convert.ToInt64(value));
}

/// <summary>BlockType stored as TEXT by name ("Paragraph"), so reordering the enum can't change saved data.</summary>
internal sealed class BlockTypeHandler : DbValueHandler<BlockType>
{
    protected override void Configure(DbParameter parameter) => parameter.DbType = DbType.String;

    protected override void SetValueCore(DbParameter parameter, BlockType value) => parameter.Value = value.ToString();

    protected override BlockType Parse(object? value) => Enum.Parse<BlockType>((string)value!);
}

/// <summary>BlockProps stored as TEXT (a JSON object).</summary>
internal sealed class BlockPropsHandler : DbValueHandler<BlockProps>
{
    protected override void Configure(DbParameter parameter) => parameter.DbType = DbType.String;

    protected override void SetValueCore(DbParameter parameter, BlockProps value) =>
        parameter.Value = BlockPropsJson.Serialize(value);

    protected override BlockProps Parse(object? value) => BlockPropsJson.Deserialize(value as string);
}
