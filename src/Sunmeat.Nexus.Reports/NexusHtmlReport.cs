using System.Globalization;
using System.Net;
using System.Text;

namespace Sunmeat.Nexus.Reports;

public sealed record NexusReportEntry(string Operation, int StatusCode, TimeSpan Elapsed);

public static class NexusHtmlReport
{
    public static string Render(IEnumerable<NexusReportEntry> entries, bool ukrainian = false)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var heading = ukrainian ? "Мережевий звіт" : "Network report";
        var operation = ukrainian ? "Операція" : "Operation";
        var status = ukrainian ? "Статус" : "Status";
        var elapsed = ukrainian ? "Тривалість (мс)" : "Elapsed (ms)";
        var language = ukrainian ? "uk" : "en";
        var details = ukrainian ? "Переглянути операції" : "View operations";
        var rows = entries.Take(10_000).ToArray();
        var html = new StringBuilder($$"""
            <!doctype html>
            <html lang="{{language}}">
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'">
            <title>{{heading}}</title>
            <style>
            body { margin: 3rem auto; max-width: 55rem; padding: 0 1.25rem; font: 1rem system-ui; color: #152137; }
            table { width: 100%; border-collapse: collapse; }
            th, td { padding: .85rem .65rem; text-align: left; border-bottom: 1px solid #d8dee8; }
            th { background: #f2f5fa; }
            </style>
            <h1>{{heading}}</h1>
            <details open>
            <summary>{{details}} ({{rows.Length.ToString(CultureInfo.InvariantCulture)}})</summary>
            <table>
            <thead><tr><th>{{operation}}</th><th>{{status}}</th><th>{{elapsed}}</th></tr></thead>
            <tbody>
            """);
        foreach (var entry in rows)
            html.Append("<tr><td>").Append(WebUtility.HtmlEncode(entry.Operation)).Append("</td><td>")
                .Append(entry.StatusCode.ToString(CultureInfo.InvariantCulture)).Append("</td><td>")
                .Append(entry.Elapsed.TotalMilliseconds.ToString("0.###", CultureInfo.InvariantCulture))
                .AppendLine("</td></tr>");
        return html.AppendLine("</tbody></table></details></html>").ToString();
    }
}
