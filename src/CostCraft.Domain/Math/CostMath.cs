namespace CostCraft.Domain.Math;

/// <summary>
/// High-precision decimal math and standard GB/T 50500 rounding helpers.
/// All financial and quantity operations strictly avoid binary floating-point types.
/// </summary>
public static class CostMath
{
    public static decimal RoundMoney(decimal value) =>
        decimal.Round(value, 2, MidpointRounding.AwayFromZero);

    public static decimal RoundUnitPrice(decimal value) =>
        decimal.Round(value, 2, MidpointRounding.AwayFromZero);

    public static decimal RoundQuantity(decimal value) =>
        decimal.Round(value, 4, MidpointRounding.AwayFromZero);

    public static decimal RoundConsumption(decimal value) =>
        decimal.Round(value, 6, MidpointRounding.AwayFromZero);

    public static decimal SafeDivide(decimal numerator, decimal denominator) =>
        denominator == 0m ? 0m : numerator / denominator;
}
