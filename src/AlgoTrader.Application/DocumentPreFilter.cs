using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using AlgoTrader.Domain;

namespace AlgoTrader.Application;

public sealed class DocumentFilterOptions
{
    public int ExplorationPercent { get; set; } = 2;
    public int MinimumCharacters { get; set; } = 250;
    public int MaximumCharacters { get; set; } = 12000;
    public int MinimumRelevantTerms { get; set; } = 2;
    public int MaximumDocumentsPerMonth { get; set; } = 10000;
    public string[] RelevantTerms { get; set; } = ["inflation","interest rate","central bank","federal reserve","ecb","earnings","revenue","guidance","geopolitical","sanction","trade","tariff","bond","yield","currency","oil","energy","supply chain","unemployment","economic","recession","market","bank","equity","stock","risk","conflict","military","technology","semiconductor","ai","chip","growth","debt","liquidity","rate hike","rate cut","export","import","gdp","policy","investment","production"];
}
public sealed record FilterDecision(bool Accepted,string Reason,SourceDocument? Prepared);
public sealed class DocumentPreFilter(DocumentFilterOptions options)
{
    private static readonly Regex Whitespace = new(@"\s+",RegexOptions.Compiled | RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1));
    private static readonly Regex Html = new(@"<[^>]{1,500}>",RegexOptions.Compiled | RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1));
    public FilterDecision Evaluate(SourceDocument document)
    {
        if(!Uri.TryCreate(document.Url,UriKind.Absolute,out var uri) || uri.Scheme is not ("https" or "http")) return new(false,"invalid-url",null);
        if(options.ExplorationPercent is <0 or >20 || options.MinimumCharacters<1 || options.MaximumCharacters<options.MinimumCharacters || options.MaximumCharacters>100000 || options.MinimumRelevantTerms<0 || options.MinimumRelevantTerms>50)throw new InvalidOperationException("Invalid DocumentFilter settings");
        var cleaned=Whitespace.Replace(Html.Replace(document.Text," ")," ").Trim();
        if(cleaned.Length<options.MinimumCharacters)return new(false,"too-short",null);
        var normalized=(document.Title+" "+cleaned).ToLowerInvariant();
        int matches=options.RelevantTerms.Where(x=>!string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).Count(term=>Regex.IsMatch(normalized,@"(?<![\p{L}\p{N}])"+Regex.Escape(term.ToLowerInvariant())+@"(?![\p{L}\p{N}])",RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(150)));
        var sample=SHA256.HashData(Encoding.UTF8.GetBytes(cleaned))[0]*100/256 < options.ExplorationPercent;
        if(matches<options.MinimumRelevantTerms&&!sample)return new(false,"not-financially-relevant",null);
        var truncated=cleaned[..Math.Min(cleaned.Length,options.MaximumCharacters)];
        var digest=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(cleaned)));
        return new(true,matches<options.MinimumRelevantTerms?"exploration-sample":"accepted",document with {Text=truncated,Sha256=digest});
    }
}

