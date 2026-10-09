using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using AlgoTrader.Application;
using AlgoTrader.Domain;
namespace AlgoTrader.Infrastructure;
public sealed class BraveSearch(HttpClient http,string apiKey):IWebSearch {
 public async Task<IReadOnlyList<WebHit>> SearchAsync(string query,int count,CancellationToken ct){if(string.IsNullOrWhiteSpace(apiKey))throw new InvalidOperationException("BRAVE_API_KEY is required for paid web search");using var req=new HttpRequestMessage(HttpMethod.Get,$"https://api.search.brave.com/res/v1/web/search?q={Uri.EscapeDataString(query)}&count={count}");req.Headers.Add("X-Subscription-Token",apiKey);using var resp=await http.SendAsync(req,ct);resp.EnsureSuccessStatusCode();using var json=JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));var list=new List<WebHit>();if(json.RootElement.TryGetProperty("web",out var web)&&web.TryGetProperty("results",out var results))foreach(var r in results.EnumerateArray()){var title=r.GetProperty("title").GetString()??"";var url=r.GetProperty("url").GetString()??"";var desc=r.TryGetProperty("description",out var d)?d.GetString():null;list.Add(new(title,url,desc));}return list;}
}
public sealed class RssSearch(HttpClient http):IWebSearch {
 public decimal MaximumCostUsd => 0m;
 static readonly string[] Feeds={"https://www.federalreserve.gov/feeds/speeches.xml","https://www.federalreserve.gov/feeds/press_monetary.xml"};
 public async Task<IReadOnlyList<WebHit>> SearchAsync(string query,int count,CancellationToken ct){var hits=new List<WebHit>();foreach(var feed in Feeds){var xml=await http.GetStringAsync(feed,ct);var doc=XDocument.Parse(xml);foreach(var item in doc.Descendants().Where(e=>e.Name.LocalName=="item")){string Get(string name)=>item.Elements().FirstOrDefault(e=>e.Name.LocalName==name)?.Value??"";var url=Get("link");if(Uri.TryCreate(url,UriKind.Absolute,out var uri)&&uri.Scheme=="https")hits.Add(new(Get("title"),url,Get("description")));}}return hits.DistinctBy(x=>x.Url).Take(Math.Clamp(count,1,10)).ToArray();}
}
public sealed class SafePageFetcher(HttpClient http):IWebDocumentFetcher {
 static bool Allowed(Uri u){if(u.Scheme!="https"||u.Port!=443||!string.IsNullOrEmpty(u.UserInfo))return false;var h=u.DnsSafeHost.ToLowerInvariant();return h=="federalreserve.gov"||h.EndsWith(".federalreserve.gov")||h=="ecb.europa.eu"||h.EndsWith(".ecb.europa.eu")||h=="bls.gov"||h.EndsWith(".bls.gov")||h=="europa.eu"||h.EndsWith(".europa.eu");}
 public async Task<string?> FetchTextAsync(string url,CancellationToken ct){if(!Uri.TryCreate(url,UriKind.Absolute,out var uri)||!Allowed(uri))return null;using var resp=await http.GetAsync(uri,HttpCompletionOption.ResponseHeadersRead,ct);if(!resp.IsSuccessStatusCode)return null;var mime=resp.Content.Headers.ContentType?.MediaType??"";if(!mime.Contains("html")&&!mime.Contains("text"))return null;if(resp.Content.Headers.ContentLength>1_000_000)return null;await using var stream=await resp.Content.ReadAsStreamAsync(ct);using var mem=new MemoryStream();var buffer=new byte[8192];int read;while((read=await stream.ReadAsync(buffer,ct))>0){if(mem.Length+read>1_000_000)return null;mem.Write(buffer,0,read);}var html=System.Text.Encoding.UTF8.GetString(mem.ToArray());html=Regex.Replace(html,@"(?is)<(script|style|nav|footer|header)\b[^>]*>.*?</\1>"," ");html=Regex.Replace(html,@"(?is)<[^>]+>"," ");html=WebUtility.HtmlDecode(html);html=Regex.Replace(html,@"\s+"," ").Trim();return html.Length>12000?html[..12000]:html;}
}

