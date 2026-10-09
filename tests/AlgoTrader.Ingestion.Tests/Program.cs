using System.IO.Compression;
using System.Text;
using System.Text.Json;
using AlgoTrader.Domain;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;

var source = new SourceDocument("id","mission","title","https://example.org","Rates increased",DateTimeOffset.UtcNow,"hash");
foreach(var sample in new[]{("", "stop"),("Rates increased","length"),("invented","stop")})
{
    var payload=JsonSerializer.Serialize(new {choices=new[]{new {finish_reason=sample.Item2,message=new {content=JsonSerializer.Serialize(new {observations=new[]{new {evidence=sample.Item1}}})}}},usage=new {prompt_tokens=10,completion_tokens=5}});
    using var client=new HttpClient(new StaticHandler(Encoding.UTF8.GetBytes(payload)));
    var ai=new OpenAiExtractor(client,"test","test",1m,1m);
    try { await ai.ExtractAsync(source,CancellationToken.None);throw new Exception("Invalid AI evidence accepted"); }
    catch(InvalidDataException) { }
}
// Exercise real archive import with a deterministic in-memory ZIP; no network or billable API.
var columns=Enumerable.Repeat("",61).ToArray();
columns[0]="123";columns[1]="20200101";columns[59]="20200102";columns[60]="https://example.org/article";
using var zipBytes=new MemoryStream();
using(var zip=new ZipArchive(zipBytes,ZipArchiveMode.Create,true))
using(var writer=new StreamWriter(zip.CreateEntry("20200102.export.CSV").Open()))
    writer.WriteLine(string.Join('\t',columns));
var dbPath=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".db");
try
{
    using var client=new HttpClient(new StaticHandler(zipBytes.ToArray()));
    var adapter=new HistoricalDocumentAdapters(client,"Data Source="+dbPath,NullLogger<HistoricalDocumentAdapters>.Instance);
    await adapter.InitializeAsync(CancellationToken.None);
    var request=new ArchiveImportRequest(new(2020,1,2),new(2020,1,2));
    var first=await adapter.ImportGdeltDailyAsync(request,CancellationToken.None);
    var second=await adapter.ImportGdeltDailyAsync(request,CancellationToken.None);
    if(first.Imported!=1||second.Imported!=0)throw new Exception("Archive import not idempotent");
    if((await adapter.ReadDocumentsAsync(new(2020,1,2,12,0,0,TimeSpan.Zero),10,CancellationToken.None)).Length!=0)throw new Exception("Archive available too early");
    if((await adapter.ReadDocumentsAsync(new(2020,1,3,2,0,0,TimeSpan.FromHours(2)),10,CancellationToken.None)).Length!=1)throw new Exception("UTC as-of query failed");
}
finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();File.Delete(dbPath); }
Console.WriteLine("PASS: AI evidence/completion guards, archive idempotence and UTC availability.");
sealed class StaticHandler(byte[] payload):HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        =>Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK){Content=new ByteArrayContent(payload)});
}
