using BarPos.Sinew.Runtime;

namespace Sinew.Tests.Unit;

/// <summary>PLANNED.md 10: the compare verb.</summary>
public sealed class CompareTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("sinew-compare-").FullName;

    public CompareTests()
    {
        File.WriteAllText(Path.Combine(_dir, "old.csv"), "id,name,amount\n1,Ada,10\n2,Ben,20\n3,Cy,30\n");
        File.WriteAllText(Path.Combine(_dir, "new.csv"), "id,name,amount,note\n1,Ada,10,x\n2,Ben,25,\n4,Dee,40,y\n");
        File.WriteAllText(Path.Combine(_dir, "twice.csv"), "id,name\n1,Ada\n1,Ann\n");
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private SinewResult Run(string code)
        => SinewEngine.Create(new SinewOptions { BaseDirectory = _dir, Notes = TextWriter.Null }).Run(code);

    private string Value(string code)
    {
        var result = Run("a = read csv \"old.csv\"\nb = read csv \"new.csv\"\n" + code);
        Assert.True(result.Success, result.Error?.Formatted);
        return result.Display!;
    }

    [Fact]
    public void Finds_added_removed_and_changed_rows()
    {
        Assert.Equal("[\"changed\", \"removed\", \"added\"]", Value("(a | compare b by id).change"));
        Assert.Equal("\"2 3 4\"", Value("join((a | compare b by id).id, \" \")"));
        Assert.Equal("[\"amount\", missing, missing]", Value("(a | compare b by id).changed"));
        Assert.Equal("[\"20\", \"30\", missing]", Value("(a | compare b by id).amount_before | map x => if x is missing do x else text(x) end"));
    }

    [Fact]
    public void A_column_only_one_table_has_is_shown_but_not_compared()
    {
        Assert.Equal("[missing, missing, \"y\"]", Value("(a | compare b by id).note"));
    }

    [Fact]
    public void Equal_tables_give_no_rows()
    {
        Assert.Equal("0", Value("a | compare a by id | count"));
    }

    [Fact]
    public void A_key_that_appears_twice_is_an_error()
    {
        var result = Run("a = read csv \"old.csv\"\nt = read csv \"twice.csv\"\na | compare t by id");
        Assert.False(result.Success);
        Assert.Contains("is in the new table twice", result.Error!.Message);
    }

    [Fact]
    public void The_key_must_be_in_both_tables()
    {
        File.WriteAllText(Path.Combine(_dir, "other.csv"), "code,name\n1,Ada\n");
        var result = Run("a = read csv \"old.csv\"\nt = read csv \"other.csv\"\na | compare t by id");
        Assert.False(result.Success);
        Assert.Equal("the table to compare with has no column 'id'", result.Error!.Message);
    }

    [Fact]
    public void Compare_needs_a_key()
    {
        var result = Run("a = read csv \"old.csv\"\na | compare a");
        Assert.False(result.Success);
        Assert.Contains("after by", result.Error!.Message);
    }
}
