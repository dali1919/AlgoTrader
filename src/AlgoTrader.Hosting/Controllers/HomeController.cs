using Microsoft.AspNetCore.Mvc;

namespace AlgoTrader.Host.Controllers;

public sealed class HomeController : Controller
{
    [HttpGet("/")]
    [Produces("text/html")]
    public ContentResult Index()
    {
        const string html = """
            <!doctype html>
            <html>
            <head>
                <meta charset="utf-8">
                <title>AlgoTrader Intelligence</title>
                <style>
                    body {
                        font: 16px system-ui;
                        max-width: 950px;
                        margin: 3em auto;
                        padding: 1em;
                        background: #111827;
                        color: #f9fafb;
                    }

                    a {
                        color: #93c5fd;
                    }

                    pre {
                        white-space: pre-wrap;
                        background: #1f2937;
                        padding: 1em;
                        border-radius: 8px;
                    }

                    button {
                        padding: .7em;
                    }
                </style>
            </head>
            <body>
                <h1>AlgoTrader Intelligence</h1>
                <p>Research monitor (read-only)</p>
                <button onclick="refresh()">Refresh</button>
                <h2>Budget (USD)</h2>
                <pre id="budget"></pre>
                <h2>Signals</h2>
                <pre id="signals"></pre>
                <h2>Documents</h2>
                <pre id="documents"></pre>
                <script>
                    async function refresh() {
                        for (const key of ["budget", "signals", "documents"]) {
                            try {
                                const response = await fetch("/api/" + key);
                                const data = await response.json();
                                document.getElementById(key).textContent =
                                    JSON.stringify(data, null, 2);
                            } catch (error) {
                                document.getElementById(key).textContent = String(error);
                            }
                        }
                    }

                    refresh();
                </script>
            </body>
            </html>
            """;

        return Content(html, "text/html");
    }
}
