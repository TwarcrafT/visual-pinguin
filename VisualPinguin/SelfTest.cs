namespace VisualPinguin;

internal static class SelfTest
{
    public static Task<int> RunAsync()
    {
        Console.WriteLine("Visual pinguin self-test");
        return Task.FromResult(0);
    }
}
