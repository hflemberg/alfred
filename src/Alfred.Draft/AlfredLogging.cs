// URLs can contain provider authorization codes. Only log host lifecycle events.
// Alfred's own messages carry only type names and status codes, never data.
public static class AlfredLogging
{
    public static bool Allows(string? category, LogLevel level) => category == "Microsoft.Hosting.Lifetime"
        || ((category == typeof(BankStore).FullName || category == BankRoutes.LogCategory
            || category == typeof(ReceiptPipeline).FullName || category == typeof(AssistantService).FullName || category == typeof(ChargePointStore).FullName
            || category == typeof(AulaSync).FullName || category == typeof(RestaurantStore).FullName || category == typeof(TripStore).FullName || category == typeof(TripLookupWorker).FullName) && level >= LogLevel.Information);
}
