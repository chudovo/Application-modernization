using Npgsql;
using Oracle.ManagedDataAccess.Client;
using Xunit;
using Xunit.Abstractions;

namespace Wholesale.Tests;

/// <summary>The data move, and the differences that are not statements of the application.</summary>
public class MigrationTests(ITestOutputHelper output)
{
    [Fact]
    public async Task Every_table_arrives_with_the_same_row_count_and_checksum()
    {
        await using var databases = await TestDatabases.CreateAsync(Engine.Postgres);
        var report = await databases.Copy!.VerifyAsync();
        foreach (var (table, source, target, same) in report) output.WriteLine($"COPY {table}: {source} rows in Oracle, {target} in PostgreSQL, checksum {(same ? "equal" : "DIFFERENT")}");
        Assert.All(report, table => Assert.True(table.Same && table.SourceRows == table.TargetRows, table.Table));
        Assert.Equal(21, report.Sum(table => table.TargetRows));
    }

    [Fact]
    public async Task The_first_schema_loses_the_time_of_day_and_the_checksum_notices()
    {
        await using var databases = await TestDatabases.CreateAsync(Engine.PostgresMechanical);
        var report = await databases.Copy!.VerifyAsync();
        foreach (var (table, source, target, same) in report) output.WriteLine($"MECHANICAL COPY {table}: {source} rows in Oracle, {target} in PostgreSQL, checksum {(same ? "equal" : "DIFFERENT")}");
        // Same number of rows everywhere, and no error while copying: DATE went into date, and the time was cut off.
        Assert.All(report, table => Assert.Equal(table.SourceRows, table.TargetRows));
        Assert.Equal(["orders"], report.Where(table => !table.Same).Select(table => table.Table));
    }

    [Fact]
    public async Task One_cent_changed_after_the_copy_is_noticed()
    {
        await using var databases = await TestDatabases.CreateAsync(Engine.Postgres);
        await using (var connection = await databases.Target!.OpenAsync())
            await connection.Command("UPDATE order_lines SET unit_price = unit_price + 0.01 WHERE order_id = 3").RunAsync();
        var report = await databases.Copy!.VerifyAsync();
        Assert.Equal(["order_lines"], report.Where(table => !table.Same).Select(table => table.Table));
    }

    [Fact]
    public async Task Sequences_continue_above_every_copied_id()
    {
        var morning = new DateTime(2027, 3, 4, 10, 0, 0);
        var lastOnOracle = 0;
        // One more order is placed on Oracle before the move. It gets id 5.
        await using var databases = await TestDatabases.CreateAsync(Engine.Postgres,
            beforeCopy: async oracle => lastOnOracle = await oracle.PlaceOrderAsync(1, morning, null, new OrderLine(5, 1)));
        var firstOnPostgres = await databases.Store.PlaceOrderAsync(1, morning, null, new OrderLine(5, 1));
        output.WriteLine($"SEQUENCE last order id on Oracle: {lastOnOracle}, first order id on PostgreSQL: {firstOnPostgres}");
        Assert.Equal(5, lastOnOracle);
        // Not 6: Oracle keeps 20 numbers in memory by default, and LAST_NUMBER is the first one after them.
        Assert.Equal(25, firstOnPostgres);
    }

    [Fact]
    public async Task The_finished_schema_refuses_an_empty_string_from_any_other_writer()
    {
        await using var databases = await TestDatabases.CreateAsync(Engine.Postgres);
        await using var connection = await databases.Target!.OpenAsync();
        var error = await Assert.ThrowsAsync<PostgresException>(() => connection.Command("UPDATE orders SET note = '' WHERE id = 1").RunAsync());
        Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
        // In Oracle the same statement succeeds, and the note is NULL afterwards.
        await using var oracle = await databases.Source.OpenAsync();
        await oracle.Command("UPDATE orders SET note = '' WHERE id = 1").RunAsync();
        Assert.Null(await oracle.Command("SELECT note FROM orders WHERE id = 1").ScalarAsync());
    }

    [Fact]
    public async Task Add_months_agrees_with_Oracle_for_every_day_of_four_years()
    {
        await using var databases = await TestDatabases.CreateAsync(Engine.Postgres);
        // 1 January 2027 to 31 December 2030 (2028 is a leap year), each day moved by -13, -1, 1, 2, 12 and 23 months.
        await using var oracle = await databases.Source.OpenAsync();
        var expected = await oracle.Command("""
            SELECT TO_CHAR(d, 'YYYY-MM-DD') || ' ' || m || ' ' || TO_CHAR(ADD_MONTHS(d, m), 'YYYY-MM-DD')
            FROM (SELECT DATE '2027-01-01' + LEVEL - 1 AS d FROM dual CONNECT BY LEVEL <= 1461),
                 (SELECT COLUMN_VALUE AS m FROM TABLE(sys.odcinumberlist(-13, -1, 1, 2, 12, 23)))
            ORDER BY d, m
            """).ListAsync(r => r.GetString(0));
        await using var postgres = await databases.Target!.OpenAsync();
        var actual = await postgres.Command("""
            SELECT to_char(d, 'YYYY-MM-DD') || ' ' || m || ' ' || to_char(add_months(d, m), 'YYYY-MM-DD')
            FROM generate_series(timestamp '2027-01-01', timestamp '2030-12-31', interval '1 day') AS d,
                 unnest(ARRAY[-13, -1, 1, 2, 12, 23]) AS m
            ORDER BY d, m
            """).ListAsync(r => r.GetString(0));
        var plain = await postgres.Command("""
            SELECT to_char(d, 'YYYY-MM-DD') || ' ' || m || ' ' || to_char(d + make_interval(months => m), 'YYYY-MM-DD')
            FROM generate_series(timestamp '2027-01-01', timestamp '2030-12-31', interval '1 day') AS d,
                 unnest(ARRAY[-13, -1, 1, 2, 12, 23]) AS m
            ORDER BY d, m
            """).ListAsync(r => r.GetString(0));
        output.WriteLine($"ADD_MONTHS {expected.Count} date and month pairs compared; the plain interval differs from Oracle in {expected.Zip(plain).Count(p => p.First != p.Second)}");
        Assert.Equal(8766, expected.Count);
        Assert.Equal(expected, actual);
    }

    // Two differences where PostgreSQL does what Oracle did not. They are recorded here instead of in the shared checks.

    [Fact]
    public async Task A_name_of_forty_characters_with_umlauts_fits_in_PostgreSQL_and_not_in_Oracle()
    {
        await using var databases = await TestDatabases.CreateAsync(Engine.Postgres);
        var name = "Müller-Lüdenscheidt-Öztürk-Größenwahn-Äh";
        Assert.Equal(40, name.Length);
        // VARCHAR2(40) is 40 bytes unless the column says CHAR. This name is 46 bytes in UTF-8.
        await using var oracle = await databases.Source.OpenAsync();
        var error = await Assert.ThrowsAsync<OracleException>(() => oracle.Command("UPDATE customers SET last_name = :name WHERE id = 1", ("name", name)).RunAsync());
        Assert.Equal(12899, error.Number);
        await using var postgres = await databases.Target!.OpenAsync();
        Assert.Equal(1, await postgres.Command("UPDATE customers SET last_name = @name WHERE id = 1", ("name", name)).RunAsync());
    }

    [Fact]
    public async Task Oracle_sorts_differently_itself_when_the_session_asks_for_a_language()
    {
        await using var databases = await TestDatabases.CreateAsync(Engine.Oracle);
        await using var oracle = await databases.Source.OpenAsync();
        Assert.Equal("BINARY", await oracle.Command("SELECT value FROM nls_session_parameters WHERE parameter = 'NLS_SORT'").ScalarAsync());
        await oracle.Command("ALTER SESSION SET NLS_SORT = GERMAN").RunAsync();
        var names = await oracle.Command("SELECT last_name FROM customers ORDER BY last_name").ListAsync(r => r.GetString(0));
        output.WriteLine($"NLS_SORT GERMAN: {string.Join(", ", names)}");
        Assert.Equal("Berg, de Vries, Österle, von Stein, Zimmer", string.Join(", ", names));
    }

    [Fact]
    public async Task The_translated_procedure_cannot_keep_its_commit()
    {
        // Why the first translation dropped the COMMIT from log_refusal: called inside a transaction, it is refused.
        await using var databases = await TestDatabases.CreateAsync(Engine.PostgresMechanical);
        await using var connection = await databases.Target!.OpenAsync();
        await connection.Command("""
            CREATE PROCEDURE log_refusal_with_commit (p_message varchar) LANGUAGE plpgsql AS $$
            BEGIN
                INSERT INTO audit_log (id, at, message) VALUES (nextval('audit_seq'), LOCALTIMESTAMP, p_message);
                COMMIT;
            END;
            $$
            """).RunAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        var error = await Assert.ThrowsAsync<PostgresException>(() => connection.Command("CALL log_refusal_with_commit('x')").In(transaction).RunAsync());
        Assert.Equal("2D000", error.SqlState);   // invalid_transaction_termination
    }
}
