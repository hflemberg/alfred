// The quantity and unit price of a line, from what the receipt states or the owner typed. Without a quantity it is one,
// unless the amount is a whole multiple of a stated unit price. Without a unit price it is the amount shared out on the
// quantity. Lines are filled when shown, so readings stored earlier need no new reading.
public static class LineUnits
{
    public static (decimal Quantity, decimal? UnitPrice) Of(decimal? amount, decimal? quantity, decimal? price)
    {
        if (quantity is > 0) return (quantity.Value, price ?? (amount is { } total ? Math.Round(total / quantity.Value, 2, MidpointRounding.AwayFromZero) : null));
        if (amount is { } sum && price is { } each && each != 0)
        {
            var times = Math.Round(sum / each);
            if (times >= 1 && Math.Abs(sum - times * each) < 0.005m) return (times, each);
        }
        return (1, amount);
    }

    // Whether two lines show the same: quantities to three decimals, prices to two.
    public static bool Same((decimal Quantity, decimal? UnitPrice) a, (decimal Quantity, decimal? UnitPrice) b) =>
        Math.Round(a.Quantity, 3) == Math.Round(b.Quantity, 3)
        && (a.UnitPrice is { } x ? b.UnitPrice is { } y && Math.Round(x, 2) == Math.Round(y, 2) : b.UnitPrice == null);
}
