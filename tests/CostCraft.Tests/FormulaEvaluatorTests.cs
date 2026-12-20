using CostCraft.Engine.Formula;

namespace CostCraft.Tests;

public sealed class FormulaEvaluatorTests
{
    [Fact]
    public void Evaluate_OperatorPrecedenceAndParentheses_ReturnsExactDecimal()
    {
        var vars = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase)
        {
            ["F1"] = 1000.50m,
            ["F2"] = 250.25m,
            ["RATE"] = 9m
        };

        var res = FormulaEvaluator.Evaluate("(F1 + F2) * RATE / 100", vars);

        Assert.True(res.Success);
        Assert.Equal(112.5675m, res.Value);
    }

    [Fact]
    public void Evaluate_UnaryOperatorsAndCaseInsensitiveVars_Works()
    {
        var vars = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase)
        {
            ["fbfx"] = 200m
        };

        var res = FormulaEvaluator.Evaluate("-50 + FBFX * +1.5", vars);

        Assert.True(res.Success);
        Assert.Equal(250m, res.Value);
    }

    [Fact]
    public void Evaluate_DivisionByZero_ReturnsFailureMessage()
    {
        var vars = new Dictionary<string, decimal> { ["A"] = 0m };

        var res = FormulaEvaluator.Evaluate("100 / A", vars);

        Assert.False(res.Success);
        Assert.Contains("除以零", res.ErrorMessage);
    }

    [Fact]
    public void Evaluate_UnknownVariable_ReturnsFailureMessage()
    {
        var vars = new Dictionary<string, decimal>();

        var res = FormulaEvaluator.Evaluate("F1 + UNKNOWN_VAR", vars);

        Assert.False(res.Success);
        Assert.Contains("未知变量", res.ErrorMessage);
    }

    [Fact]
    public void ExtractVariables_ReturnsDistinctUppercaseNames()
    {
        var vars = FormulaEvaluator.ExtractVariables("F1 + f2 * RATE / 100 + F1");

        Assert.Equal(3, vars.Count);
        Assert.Contains("F1", vars);
        Assert.Contains("F2", vars);
        Assert.Contains("RATE", vars);
    }
}
