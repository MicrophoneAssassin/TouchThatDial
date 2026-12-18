namespace TouchThatDial;

/// <summary>Arctis-style ChatMix curve. Balance runs from -100 (all Game) to +100 (all Chat).</summary>
internal static class ChatMix
{
    public const int Min = -100;
    public const int Max = 100;

    public static int Clamp(int balance) => Math.Clamp(balance, Min, Max);

    public static (float Game, float Chat) Volumes(int balance)
    {
        balance = Clamp(balance);
        if (balance == 0) return (1.0f, 1.0f);
        if (balance < 0) return (1.0f, 1.0f - (Math.Abs(balance) / 100.0f));
        return (1.0f - (balance / 100.0f), 1.0f);
    }

    public static int Percent(float volume) => (int)Math.Round(volume * 100);

    /// <summary>e.g. "Center (100% / 100%)", "Game +30 (100% / 70%)".</summary>
    public static string Describe(int balance)
    {
        var (game, chat) = Volumes(balance);
        string where = balance switch
        {
            0 => "Center",
            < 0 => $"Game +{-balance}",
            _ => $"Chat +{balance}",
        };
        return $"{where} ({Percent(game)}% / {Percent(chat)}%)";
    }
}
