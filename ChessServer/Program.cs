public class Program
{
    public static async Task Main(string[] args)
    {
        var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (s, e) => { e.Cancel = true; cts.Cancel(); };
        var port = 55555;
        var server = new Server();
        await server.StartAsync(port, cts.Token);
    }
}