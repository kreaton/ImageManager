using MetaFileIndexer.Core;

namespace MetaFileIndexer.Tests;

public sealed class ConditionBuilderTests : IDisposable
{
    private readonly TestFolder _test = new();

    public void Dispose() => _test.Dispose();

    private static ViewColumn Column(string name) => ConditionBuilder.Columns.Single(c => c.Name == name);

    private static string Sql(string column, ConditionOperator op, string? value = null) =>
        ConditionBuilder.ToSql(new Condition(Column(column), op, value), out _)!;

    [Fact]
    public void Every_column_is_in_file_view()
    {
        using var connection = Core.Schema.Open(_test.Database);
        foreach (var column in ConditionBuilder.Columns)
            Core.Schema.Scalar(connection, $"SELECT {column.Name} FROM file_view LIMIT 1");
    }

    [Fact]
    public void Conditions_become_sql_with_values_quoted()
    {
        Assert.Equal("make LIKE '%o''brien%' ESCAPE '\\'", Sql("make", ConditionBuilder.Contains, "o'brien"));
        Assert.Equal("name LIKE 'IMG\\_%' ESCAPE '\\'", Sql("name", ConditionBuilder.StartsWith, "IMG_"));
        Assert.Equal("country = 'Denmark' COLLATE NOCASE", Sql("country", ConditionBuilder.Is, "Denmark"));
        Assert.Equal("sharpness < 150", Sql("sharpness", ConditionBuilder.Less, "150"));
        Assert.Equal("size >= 1.5", Sql("size", ConditionBuilder.GreaterOrEqual, "1.5"));
        Assert.Equal("best_date LIKE '2021-03%' ESCAPE '\\'", Sql("best_date", ConditionBuilder.In, "2021-03"));
        Assert.Equal("best_date < '2020'", Sql("best_date", ConditionBuilder.Before, "2020"));
        Assert.Equal("(quality IS NULL OR quality = '')", Sql("quality", ConditionBuilder.IsEmpty));
        Assert.Equal("latitude IS NOT NULL", Sql("latitude", ConditionBuilder.IsNotEmpty));
    }

    [Fact]
    public void Bad_or_missing_values_are_left_out_with_a_reason()
    {
        var (sql, errors) = ConditionBuilder.Combine(
        [
            new(Column("width"), ConditionBuilder.Greater, "wide"),
            new(Column("make"), ConditionBuilder.Is, ""),
            new(Column("kind"), ConditionBuilder.Is, "image"),
        ], all: true);
        Assert.Equal("kind = 'image' COLLATE NOCASE", sql);
        Assert.Equal(2, errors.Count);
    }

    [Fact]
    public void Conditions_join_with_and_or_or_and_keep_a_hand_written_one()
    {
        Condition[] conditions = [new(Column("kind"), ConditionBuilder.Is, "image"), new(Column("width"), ConditionBuilder.Greater, "4000")];
        Assert.Equal("kind = 'image' COLLATE NOCASE OR width > 4000", ConditionBuilder.Combine(conditions, all: false).Sql);
        Assert.Equal("(size > 1 OR size < 0) AND kind = 'image' COLLATE NOCASE AND width > 4000",
            ConditionBuilder.Combine(conditions, all: true, extra: "size > 1 OR size < 0").Sql);
        Assert.Equal("size > 1", ConditionBuilder.Combine([], all: true, extra: " size > 1 ").Sql);
    }

    [Fact]
    public async Task Count_and_common_values_read_the_database()
    {
        _test.Write("a.txt", "one");
        _test.Write("b.txt", "two");
        _test.Write("c.md", "three");
        await _test.Scan();

        Assert.Equal(2, ConditionBuilder.Count(_test.Database, "extension = 'txt'"));
        Assert.Equal(3, ConditionBuilder.Count(_test.Database, ""));
        Assert.Equal(["txt", "md"], ConditionBuilder.CommonValues(_test.Database, Column("extension")));
        Assert.Throws<Microsoft.Data.Sqlite.SqliteException>(() => ConditionBuilder.Count(_test.Database, "no_such_column = 1"));
    }
}
