using System.ComponentModel.DataAnnotations;
using System.Reflection;
using Tillcarry.Api.Auth;
using Tillcarry.Api.Controllers;
using Tillcarry.Api.Data;
using Tillcarry.Api.Domain;
using Tillcarry.Api.Exports;

namespace Tillcarry.Api.Tests;

[Trait("Category", "Unit")]
public class MoneyTests
{
    [Theory]
    [InlineData("0.125", "0.13")]
    [InlineData("0.135", "0.14")]
    [InlineData("2.675", "2.68")]
    [InlineData("-0.125", "-0.13")]
    [InlineData("10.004", "10.00")]
    public void Rounding_goes_half_away_from_zero_like_PostgreSQL(string input, string expected) =>
        Assert.Equal(decimal.Parse(expected), Money.Round(decimal.Parse(input)));

    [Fact]
    public void A_percent_discount_comes_off_the_line_by_percent()
    {
        // 3 x 83.18 = 249.54, 10 percent off is 224.586, which rounds to 224.59
        Assert.Equal(224.59m, Money.LineTotal(3m, 83.18m, 10m, Money.PercentDiscount));
    }

    [Theory]
    [InlineData("3", "83.18", "10", "219.54")]    // 10.00 off each of three
    [InlineData("1", "83.18", "10", "73.18")]
    [InlineData("0.5", "10.01", "0.25", "4.88")]  // 0.125 off, taken as 0.13 before it comes off
    [InlineData("-2", "5.00", "1.00", "-8.00")]   // a return gives back what was paid
    public void A_fixed_discount_comes_off_each_unit(string quantity, string price, string discount, string expected) =>
        Assert.Equal(decimal.Parse(expected), Money.LineTotal(
            decimal.Parse(quantity), decimal.Parse(price), decimal.Parse(discount), Money.FixedDiscount));

    [Fact]
    public void A_percent_discount_is_rounded_to_the_cent_before_it_comes_off() =>
        // 10 percent of 83.15 is 8.315, which the till takes off as 8.32
        Assert.Equal(74.83m, Money.LineTotal(1m, 83.15m, 10m, Money.PercentDiscount));

    [Fact]
    public void No_discount_is_quantity_times_price() =>
        Assert.Equal(249.54m, Money.LineTotal(3m, 83.18m, 0m, Money.PercentDiscount));

    [Fact]
    public void A_fractional_quantity_keeps_exact_decimals()
    {
        // 0.333 x 10.00 = 3.33 exactly. A double would carry a binary tail.
        Assert.Equal(3.33m, Money.LineTotal(0.333m, 10m, 0m, Money.PercentDiscount));
    }

    [Fact]
    public void Amounts_travel_as_exact_strings()
    {
        Assert.Equal("106.66", Money.Text(106.66m));
        Assert.Equal("5.50", Money.Cents(5.5m));
        Assert.Equal("0.00", Money.Cents(0m));
    }

    [Fact]
    public void No_model_or_response_property_holds_a_float_or_double()
    {
        var types = typeof(Item).Assembly.GetTypes()
            .Where(t => t.Namespace is "Tillcarry.Api.Data" or "Tillcarry.Api.Controllers" or "Tillcarry.Api.Domain");
        var offenders = types.SelectMany(t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static)
                .Where(p => Nullable.GetUnderlyingType(p.PropertyType) is { } inner
                    ? inner == typeof(double) || inner == typeof(float)
                    : p.PropertyType == typeof(double) || p.PropertyType == typeof(float))
                .Select(p => $"{t.Name}.{p.Name}"))
            .ToList();
        Assert.Empty(offenders);
    }
}

[Trait("Category", "Unit")]
public class RoleRuleTests
{
    [Fact]
    public void A_manager_token_carries_all_four_abilities() =>
        Assert.Equal(["items:read", "sales:read", "reports:read", "exports:create"], Abilities.For(Roles.Manager));

    [Fact]
    public void A_cashier_token_reads_items_and_sales_only() =>
        Assert.Equal(["items:read", "sales:read"], Abilities.For(Roles.Cashier));

    [Theory]
    [InlineData("")]
    [InlineData("owner")]
    [InlineData("MANAGER")]
    public void An_unknown_role_gets_the_cashier_set(string role) =>
        Assert.Equal(Abilities.For(Roles.Cashier), Abilities.For(role));

    [Theory]
    [InlineData(Roles.Cashier, Abilities.ReportsRead)]
    [InlineData(Roles.Cashier, Abilities.ExportsCreate)]
    public void A_cashier_never_holds_a_manager_ability(string role, string ability) =>
        Assert.DoesNotContain(ability, Abilities.For(role));

    [Fact]
    public void An_export_is_visible_to_its_owner_only()
    {
        Assert.True(ExportAccess.CanView(7, 7));
        Assert.False(ExportAccess.CanView(7, 8));
    }
}

[Trait("Category", "Unit")]
public class QueryHelperTests
{
    [Theory]
    [InlineData("100%", "%100\\%%")]
    [InlineData("a_b", "%a\\_b%")]
    [InlineData("C:\\tmp", "%c:\\\\tmp%")]
    [InlineData("Pen", "%pen%")]
    public void A_search_term_is_lowered_and_its_wildcards_escaped(string input, string expected) =>
        Assert.Equal(expected, LikeEscape.Contains(input));

    [Fact]
    public void A_token_is_stored_as_a_64_character_hash_never_as_itself()
    {
        var token = TokenHasher.NewToken();
        var hash = TokenHasher.Hash(token);
        Assert.Equal(64, hash.Length);
        Assert.DoesNotContain(token, hash);
        Assert.Equal(hash, TokenHasher.Hash(token));
    }

    [Fact]
    public void Two_new_tokens_differ_and_are_long_enough()
    {
        var a = TokenHasher.NewToken();
        var b = TokenHasher.NewToken();
        Assert.NotEqual(a, b);
        Assert.True(a.Length >= 43);
    }

    [Fact]
    public void A_wrong_password_and_an_unknown_user_are_both_refused()
    {
        var passwords = new PasswordService();
        var user = new AppUser { Email = "a@b.test", PasswordHash = passwords.Hash("right") };
        Assert.True(passwords.Verify(user, "right"));
        Assert.False(passwords.Verify(user, "wrong"));
        Assert.False(passwords.Verify(null, "right"));
    }

    [Fact]
    public void The_retry_wait_is_5_then_30_seconds_unless_configured()
    {
        var options = new ExportOptions();
        Assert.Equal(TimeSpan.FromSeconds(5), options.BackoffBefore(2));
        Assert.Equal(TimeSpan.FromSeconds(30), options.BackoffBefore(3));
    }
}

[Trait("Category", "Unit")]
public class DateRangeTests
{
    private static List<ValidationResult> Check(DateRangeQuery q) => q.Validate(new ValidationContext(q)).ToList();

    [Fact]
    public void A_proper_range_passes() =>
        Assert.Empty(Check(new DateRangeQuery { From = "2025-09-01", To = "2025-09-30" }));

    [Theory]
    [InlineData("09/01/2025", "2025-09-30")]
    [InlineData("2025-9-1", "2025-09-30")]
    [InlineData("2025-09-01", "not a date")]
    public void A_date_must_be_written_year_month_day(string from, string to) =>
        Assert.NotEmpty(Check(new DateRangeQuery { From = from, To = to }));

    [Fact]
    public void The_end_may_not_come_before_the_start() =>
        Assert.NotEmpty(Check(new DateRangeQuery { From = "2025-09-30", To = "2025-09-01" }));

    [Fact]
    public void An_export_may_span_a_year_but_not_more()
    {
        Assert.Empty(Check(new ExportRequest { From = "2025-01-01", To = "2026-01-02" }));
        Assert.NotEmpty(Check(new ExportRequest { From = "2025-01-01", To = "2026-01-03" }));
    }

    [Fact]
    public void A_report_has_no_length_limit() =>
        Assert.Empty(Check(new DateRangeQuery { From = "2000-01-01", To = "2025-01-01" }));
}
