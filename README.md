# SAP Business One MCP server, read-only

Lets Claude, or any other MCP client, answer questions about orders, stock and overdue invoices in SAP Business One. It cannot change anything there.

Try it with made-up data. You don't need SAP, only the .NET 10 SDK:

```bash
git clone https://github.com/heliofilho2/sap-b1-mcp-readonly.git
cd sap-b1-mcp-readonly
dotnet build src/SapB1.Mcp -c Release
claude mcp add sap-b1 -- dotnet "$PWD/src/SapB1.Mcp/bin/Release/net10.0/SapB1.Mcp.dll" --demo
```

Then ask: *"Can we ship order 1001 with the stock we have?"* or *"Which customers are late, and by how much?"*

## Tools

| Tool | Answers |
|---|---|
| `search_partners` | Who is this customer, supplier or lead, and what is the balance? |
| `list_open_orders` | What still has to be delivered, and what is due first? |
| `get_order` | What is in this order, and how much of each line is still open? |
| `check_stock` | How much is on hand, promised, on order and really available? |
| `list_overdue_invoices` | Who is late, how many days, and how much is left to pay? |

## Why it cannot write

Telling a model "please only read" is not a protection. Here it takes three layers:

```mermaid
flowchart LR
    M[Model] --> T[5 read tools] --> C[Client without write methods] --> G{Guard} -->|GET on 4 collections, or Login| S[(SAP)]
    G -->|anything else| X[Blocked before the network]
```

The guard sits under the HTTP client and works from a list of what is allowed. A new tool with a bug, a `$batch` call or a redirect to another address stops there. The tests send 16 forbidden requests and check that none arrives, and one test shows that the same write goes through when the guard is removed.

For real use, also give it a SAP user that only has read permission. That is the one layer that does not depend on this code.

## Decisions

- **The model never writes a query.** It fills in a name or a code, and quotes are escaped, so text cannot change the filter.
- **It says when the list was cut.** Each answer carries `more`, so ten rows are not presented as the total.
- **The amount matches the currency.** SAP keeps `DocTotal` in local currency even when the order is in dollars. The tools return the foreign amount in that case.
- **Less data leaves SAP.** Tax numbers, phones, e-mails and free-text comments are never requested. Comments are also where someone could hide instructions for the model.
- **One login for many calls.** When the session expires, parallel calls renew it once.

## Use it with a real SAP

Set these variables in your MCP client and remove `--demo`:

| Variable | Example |
|---|---|
| `B1_URL` | `https://sap.example.com:50000/b1s/v2/` |
| `B1_COMPANY` | `SBODEMOUS` |
| `B1_USER`, `B1_PASSWORD` | a user with read permission only |

The address must use `https`, except on `localhost`. If the certificate is self-signed, install it on the machine; there is no option to skip the check. Each request is logged to stderr, including the text searched.

What the tools return goes to the AI provider you use. Check that your company allows it.

## Limits

- I tested it against the fake SAP in this repository, not against a real one. Start with a test database.
- It uses version 2 of the Service Layer (OData 4).
- Stock is the total of all warehouses.
- On some databases the search is case-sensitive.

## Tests

```bash
dotnet test tests/SapB1.Mcp.Tests
```

A real MCP client talks to the real server, over pipes and also as a separate process. Only SAP is fake, and it refuses unknown fields and filters.

Not affiliated with SAP. MIT license.
