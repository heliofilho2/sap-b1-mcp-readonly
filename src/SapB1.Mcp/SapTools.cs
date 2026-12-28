using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace SapB1.Mcp;

public sealed record Page<T>(IReadOnlyList<T> Items, [property: Description("True when SAP has more rows than the ones returned.")] bool More);
public sealed record Partner(string Code, string Name, string Type, decimal Balance);
public sealed record Order(int Number, string PartnerCode, string PartnerName, string Date, string DueDate, decimal Total, string Currency, bool Open);
public sealed record OrderLine(string ItemCode, string Description, decimal Quantity, decimal OpenQuantity, decimal Price, string Currency);
public sealed record OrderDetail(Order Order, IReadOnlyList<OrderLine> Lines);
public sealed record Stock(string ItemCode, string Name, decimal OnHand, decimal Committed, decimal OnOrder, decimal Available);
public sealed record OverdueInvoice(int Number, string PartnerCode, string PartnerName, string DueDate, int DaysLate, decimal AmountDue, string Currency);

/// <summary>
/// The questions a model can ask. Each tool returns only the fields it needs:
/// no tax numbers, phones, e-mails or free-text comments leave SAP.
/// </summary>
[McpServerToolType]
public sealed class SapTools(SapClient sap, TimeProvider clock)
{
    private const string OrderFields = "DocNum,CardCode,CardName,DocDate,DocDueDate,DocTotal,DocTotalFc,DocCurrency,DocumentStatus";
    private const string LimitHelp = "How many rows to return, from 1 to 50.";

    [McpServerTool(Name = "search_partners", Title = "Search business partners", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Finds customers, suppliers and leads by part of the name or by the start of the code. On some databases upper and lower case matter, so try another spelling before saying there is no match.")]
    public Task<Page<Partner>> SearchPartners(
        [Description("Part of the name, or the start of the code.")] string text,
        [Description(LimitHelp)] int limit = 10,
        CancellationToken ct = default) => Run(async () =>
    {
        var value = Quote(text, "text");
        var filter = $"contains(CardName,{value}) or startswith(CardCode,{value})";
        return await ReadAsync("BusinessPartners", "CardCode,CardName,CardType,CurrentAccountBalance", filter, "CardCode", limit,
            r => new Partner(Text(r, "CardCode"), Text(r, "CardName"), Text(r, "CardType") switch
            {
                "cCustomer" => "customer",
                "cSupplier" => "supplier",
                "cLid" => "lead",
                var other => other,
            }, Number(r, "CurrentAccountBalance")), ct);
    });

    [McpServerTool(Name = "list_open_orders", Title = "List open sales orders", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Lists sales orders not fully delivered yet, the ones due first on top.")]
    public Task<Page<Order>> ListOpenOrders(
        [Description("Exact partner code. Leave empty for all customers.")] string? partnerCode = null,
        [Description(LimitHelp)] int limit = 10,
        CancellationToken ct = default) => Run(() =>
        ReadAsync("Orders", OrderFields, OpenFrom(partnerCode), "DocDueDate", limit, ToOrder, ct));

    [McpServerTool(Name = "get_order", Title = "Get one sales order", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Returns one sales order with its lines. If the number was used more than once, returns the newest order.")]
    public Task<OrderDetail> GetOrder(
        [Description("The order number people see in SAP (DocNum).")] int number,
        CancellationToken ct = default) => Run(async () =>
    {
        var page = await ReadAsync("Orders", OrderFields + ",DocumentLines", $"DocNum eq {number}", "DocEntry desc", 1,
            r => new OrderDetail(ToOrder(r), r.GetProperty("DocumentLines").EnumerateArray().Select(l => new OrderLine(
                Text(l, "ItemCode"), Text(l, "ItemDescription"), Number(l, "Quantity"),
                Number(l, "RemainingOpenQuantity"), Number(l, "Price"), Text(l, "Currency"))).ToList()), ct);
        return page.Items.Count > 0 ? page.Items[0] : throw new McpException($"There is no sales order {number}.");
    });

    [McpServerTool(Name = "check_stock", Title = "Check stock", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Shows stock by item, all warehouses together. Available is what is on hand minus what is already promised to customers, and can be negative.")]
    public Task<Page<Stock>> CheckStock(
        [Description("Part of the item name, or the start of the item code.")] string text,
        [Description(LimitHelp)] int limit = 10,
        CancellationToken ct = default) => Run(async () =>
    {
        var value = Quote(text, "text");
        var filter = $"contains(ItemName,{value}) or startswith(ItemCode,{value})";
        return await ReadAsync("Items", "ItemCode,ItemName,QuantityOnStock,QuantityOrderedByCustomers,QuantityOrderedFromVendors", filter, "ItemCode", limit,
            r =>
            {
                var onHand = Number(r, "QuantityOnStock");
                var committed = Number(r, "QuantityOrderedByCustomers");
                return new Stock(Text(r, "ItemCode"), Text(r, "ItemName"), onHand, committed,
                    Number(r, "QuantityOrderedFromVendors"), onHand - committed);
            }, ct);
    });

    [McpServerTool(Name = "list_overdue_invoices", Title = "List overdue invoices", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Lists unpaid customer invoices past the due date, the oldest first. Amounts can be in different currencies: do not add them up without checking.")]
    public Task<Page<OverdueInvoice>> ListOverdueInvoices(
        [Description("Exact partner code. Leave empty for all customers.")] string? partnerCode = null,
        [Description(LimitHelp)] int limit = 10,
        CancellationToken ct = default) => Run(async () =>
    {
        var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
        // Oldest first, so the overdue ones are always at the start of the list.
        var page = await ReadAsync("Invoices",
            "DocNum,CardCode,CardName,DocDueDate,DocTotal,DocTotalFc,PaidToDate,PaidToDateFC,DocCurrency", OpenFrom(partnerCode), "DocDueDate", limit,
            r =>
            {
                var due = DateOnly.ParseExact(Date(r, "DocDueDate"), "yyyy-MM-dd");
                return new OverdueInvoice(Number32(r, "DocNum"), Text(r, "CardCode"), Text(r, "CardName"), Date(r, "DocDueDate"),
                    today.DayNumber - due.DayNumber, Amount(r, "DocTotal", "DocTotalFc") - Amount(r, "PaidToDate", "PaidToDateFC"),
                    Text(r, "DocCurrency"));
            }, ct);
        var late = page.Items.TakeWhile(i => i.DaysLate > 0).ToList();
        return new Page<OverdueInvoice>(late, page.More && late.Count == page.Items.Count);
    });

    private async Task<Page<T>> ReadAsync<T>(
        string collection, string fields, string filter, string order, int limit, Func<JsonElement, T> map, CancellationToken ct)
    {
        var query = $"{collection}?$select={fields}&$filter={Uri.EscapeDataString(filter)}&$orderby={Uri.EscapeDataString(order)}";
        var (rows, more) = await sap.ListAsync(query, Math.Clamp(limit, 1, 50), ct);
        return new Page<T>(rows.Select(map).ToList(), more);
    }

    /// <summary>Turns known failures into a message the model can act on. Anything else stays generic.</summary>
    private static async Task<T> Run<T>(Func<Task<T>> read)
    {
        try
        {
            return await read();
        }
        catch (SapException e)
        {
            throw new McpException($"SAP refused the request ({e.Code}): {e.Message}", e);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException { InnerException: TimeoutException })
        {
            throw new McpException("Could not reach the SAP Service Layer. Check the address and if the service is up.", e);
        }
    }

    private static string OpenFrom(string? partnerCode) => string.IsNullOrWhiteSpace(partnerCode)
        ? "DocumentStatus eq 'bost_Open'"
        : $"DocumentStatus eq 'bost_Open' and CardCode eq {Quote(partnerCode, "partnerCode")}";

    /// <summary>Text from the model becomes an OData string: doubled quotes keep it from changing the filter.</summary>
    private static string Quote(string value, string name)
    {
        value = value.Trim();
        if (value.Length is 0 or > 100) throw new McpException($"{name} must have between 1 and 100 characters.");
        return $"'{value.Replace("'", "''")}'";
    }

    private static Order ToOrder(JsonElement r) => new(
        Number32(r, "DocNum"), Text(r, "CardCode"), Text(r, "CardName"), Date(r, "DocDate"), Date(r, "DocDueDate"),
        Amount(r, "DocTotal", "DocTotalFc"), Text(r, "DocCurrency"), Text(r, "DocumentStatus") == "bost_Open");

    /// <summary>
    /// DocTotal is always in local currency. When the document is in another currency, the amount that
    /// matches DocCurrency is the FC one.
    /// </summary>
    private static decimal Amount(JsonElement r, string local, string foreign) =>
        Number(r, "DocTotalFc") != 0 ? Number(r, foreign) : Number(r, local);

    private static string Text(JsonElement r, string name) =>
        r.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
    private static decimal Number(JsonElement r, string name) =>
        r.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDecimal() : 0;
    private static int Number32(JsonElement r, string name) => r.GetProperty(name).GetInt32();
    private static string Date(JsonElement r, string name) => Text(r, name) is { Length: >= 10 } d ? d[..10] : "";
}
