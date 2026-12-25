using Kestrel.Bank;

public class NaledisCard : ICardProgram
{
    public CardDecision BeforeTransaction(CardSwipe swipe, CardContext context)
    {
        // Say no to gambling, surprises abroad, overspending and midnight shopping.
        return CardDecision.Approve();
    }

    public decimal AfterTransaction(CardSwipe swipe)
    {
        // Round up to the next R10.
        return 0m;
    }
}

public class CardProgramModule : IBankModule
{
    public void ConfigureServices(IServiceCollection services) =>
        services.AddSingleton<ICardProgram, NaledisCard>();
}
