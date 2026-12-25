using Kestrel.Bank;

public class NaledisCard : ICardProgram
{
    private const string Gambling = "7995";
    private const decimal NightLimit = 1_000m;

    public CardDecision BeforeTransaction(CardSwipe swipe, CardContext context)
    {
        if (swipe.Mcc == Gambling)
            return CardDecision.Decline("Gambling is blocked on this card");

        if (swipe.CountryCode != "ZA" && !context.TravelMode)
            return CardDecision.Decline("Turn on travel mode to use this card abroad");

        if (context.SpentToday + swipe.Amount > context.DailyLimit)
            return CardDecision.Decline("This would go over today's limit");

        if (IsNight(swipe.At) && swipe.Amount > NightLimit)
            return CardDecision.Decline("Big purchases can wait until morning");

        return CardDecision.Approve();
    }

    public decimal AfterTransaction(CardSwipe swipe)
    {
        if (swipe.Currency != "ZAR") return 0m;
        var remainder = swipe.Amount % 10;
        return remainder == 0 ? 0m : 10 - remainder;
    }

    private static bool IsNight(DateTime utc)
    {
        var hour = utc.AddHours(2).Hour; // Johannesburg is UTC+2 all year
        return hour is >= 23 or < 5;
    }
}

public class CardProgramModule : IBankModule
{
    public void ConfigureServices(IServiceCollection services) =>
        services.AddSingleton<ICardProgram, NaledisCard>();
}
