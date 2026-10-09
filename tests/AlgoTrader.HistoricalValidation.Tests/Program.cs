using AlgoTrader.Prediction;
static void Assert(bool ok,string message){if(!ok)throw new Exception(message);}
var now=new DateTimeOffset(2018,1,1,0,0,0,TimeSpan.Zero);
var decisions=new List<HistoricalDecision>();var signals=new List<HistoricalSignal>();
for(int i=0;i<360;i++){
    var t=now.AddDays(i*3);var feature=i%7/7.0;var outcome=i%7>=4;
    decisions.Add(new($"d{i}","scenario","armed-conflict",t,t.AddDays(2),outcome,outcome?-.02:0,["tension"],[feature]));
    signals.Add(new($"s{i}","scenario",t.AddHours(-1),"tension",feature,"https://example.org/historical",t.AddHours(-2)));
}
var prices=Enumerable.Range(0,1200).Select(i=>new HistoricalPrice("TEST",now.AddDays(i),100+i*.05)).ToArray();
var report=HistoricalValidation.Run("armed-conflict",decisions,signals,prices);
Assert(report.Folds.Length>0,"Expected out-of-sample folds");
Assert(report.Folds.All(f=>f.TrainingCount>=30&&f.TestCount>0),"Invalid folds");
var leaked=signals.ToArray();leaked[0]=leaked[0] with {AvailableAt=now.AddDays(1)};
try{HistoricalValidation.BuildPointInTimeDecisions(decisions,leaked);throw new Exception("Leakage accepted");}
catch(InvalidOperationException){}
try{HistoricalValidation.Run("armed-conflict",decisions,signals,Enumerable.Range(0,501).Select(i=>new HistoricalPrice($"SYM{i}",now,100)));throw new Exception("Asset cap bypassed");}
catch(InvalidOperationException){}
Assert(HistoricalValidation.CaseStudies.Length==4,"Missing cases");
Console.WriteLine($"PASS synthetic-only: folds={report.Folds.Length}, leakage guard, 500 asset cap, cases=4. Not real historical model validation.");
