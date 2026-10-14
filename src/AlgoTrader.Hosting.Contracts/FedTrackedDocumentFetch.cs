using AlgoTrader.Application;

namespace AlgoTrader.HostV6;

public sealed record FedTrackedDocumentFetch(string AttemptId, string CaptureId, DateTimeOffset CapturedAt, WebDocumentFetchResult Fetch);
