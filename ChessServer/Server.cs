using System.Net;
using System.Net.Sockets;
using System.Numerics;
using System.Text;
using static System.Net.Mime.MediaTypeNames;

class Server
{
    public static Server? Instance { get; private set; }
    private TcpListener? listener;
    private ChessGameManager? gameManager;
    private List<TcpClient> clientList = new List<TcpClient>();
    public Server()
    {
        Instance = this;
    }
    public async Task StartAsync(int port, CancellationToken token)
    {
        listener = new TcpListener(IPAddress.Any, port);
        listener.Start();
        Console.WriteLine($"Chess server started on port {port}.");
        while (!token.IsCancellationRequested)
        {
            var client = await listener.AcceptTcpClientAsync(token);
            _ = HandleClientAsync(client, token);
        }
    }
    private async Task HandleClientAsync(TcpClient client, CancellationToken token)
    {
        clientList.Add(client);

        var remote = client.Client.RemoteEndPoint?.ToString() ?? "unknown";
        Console.WriteLine($"[+] {remote} connected");

        var stream = client.GetStream();
        byte[] buffer = new byte[4096];
        StringBuilder sb = new StringBuilder();
        while (!token.IsCancellationRequested)
        {
            int read = await stream.ReadAsync(buffer, 0, buffer.Length, token);
            if (read <= 0) break;

            string chunk = System.Text.Encoding.UTF8.GetString(buffer, 0, read);
            sb.Append(chunk);

            while (true)
            {
                string s = sb.ToString();
                int index = s.IndexOf('\n');
                if (index == -1) break;

                string packet = s.Substring(0, index).Trim();
                sb.Remove(0, index + 1);

                ProgressPacket(client, packet);
            }
        }
        Console.WriteLine($"[-] {remote} disconnected");
        clientList.Remove(client);
        client.Close();
    }
    private void ProgressPacket(TcpClient client, string msg)
    {
        Console.WriteLine($"receive: {msg}");
        var packet = msg.Split('|');
        switch (packet[0])
        {
            case "CREATE_ROOM":
                {
                    if (gameManager == null) gameManager = new ChessGameManager();
                    var room = gameManager.CreateRoom(packet[1], client);
                    SendMessage(client, $"LOG|ROOM_CREATED|{room.id}");
                    break;
                }
            case "ENTER_ROOM":
                {
                    if (gameManager == null)
                    {
                        SendMessage(client, "ERROR|No rooms available");
                        break;
                    }
                    try
                    {
                        gameManager.EnterRoom(packet[1], packet[2], client);
                        SendMessage(client, $"LOG|ENTERED_ROOM:{packet[1]}");
                    }
                    catch (Exception ex)
                    {
                        SendMessage(client, $"ERROR|{ex.Message}");
                    }
                    break;
                }
            case "LIST_ROOMS":
                {
                    if (gameManager == null)
                    {
                        SendMessage(client, "ERROR|No rooms available");
                        break;
                    }
                    var rooms = gameManager.GetRooms();
                    foreach(var room in rooms)
                    {
                        SendMessage(client, $"NEW_ROOM|{room.id}|{room.roomName}|{room.player.Count()}");
                    }
                    //string response = "ROOM_LIST|" + string.Join(",", rooms.Select(r => $"{r.id}:{r.roomName}"));
                    break;
                }
            case "PIECE_MOVE":
                {
                    foreach(var room in gameManager.GetRooms())
                    {
                        if (room.player[0] == client)
                        {
                            SendMessage(room.player[1], $"PIECE_MOVE|{packet[2]}|{packet[3]}");
                        }
                        else if (room.player[1] == client)
                        {
                            SendMessage(room.player[0], $"PIECE_MOVE|{packet[2]}|{packet[3]}");
                        }
                    }
                    break;
                }
            case "TURN_CHANGE":
                {
                    Room room = gameManager.GetRoom(packet[1]);
                    if (room == null)
                        break;
                    room.turn = packet[2];
                    break;
                }
            case "END":
                {
                    var room = gameManager.GetRoom(packet[1]);
                    if (room == null)
                    {
                        Console.WriteLine("ROOM IS NULL");
                        break;
                    }
                    SendMessage(room.player[0], $"END|{packet[2]}");
                    SendMessage(room.player[1], $"END|{packet[2]}");
                    gameManager.RemoveRoom(packet[1]);
                    break;
                }
        }
    }
    public void BroadcastMessage(string message)
    {
        message += "\n";
        byte[] data = System.Text.Encoding.UTF8.GetBytes(message);
        foreach (var client in clientList)
        {
            if (client.Connected)
            {
                try
                {
                    client.GetStream().Write(data, 0, data.Length);
                }
                catch { }
            }
        }
    }
    public void SendMessage(TcpClient client, string message)
    {
        message += "\n";
        byte[] data = System.Text.Encoding.UTF8.GetBytes(message);
        if (client.Connected)
        {
            try
            {
                client.GetStream().Write(data, 0, data.Length);
            }
            catch { }
        }
    }
}
class Room
{
    public CancellationTokenSource timerToken = new CancellationTokenSource();
    public string? roomName { get; set; }
    public string? id { get; set; }
    public string? turn = "WHITE";
    public int? whiteTime = 600;
    public int? blackTime = 600;
    public string[]? playerName = new string[2];
    public TcpClient[]? player = new TcpClient[2];
}

class ChessGameManager
{
    private List<Room> rooms = new List<Room>();
    public Room CreateRoom(string name, TcpClient player)
    {
        var room = new Room { roomName = name, id = Guid.NewGuid().ToString() };
        rooms.Add(room);
        //Server.Instance?.SendMessage(player, $"LOG|ROOM_CREATED|{room.id}");
        Server.Instance?.BroadcastMessage($"NEW_ROOM|{room.id}|{room.roomName}|{room.player.Count()}");
        return room;
    }
    public void EnterRoom(string roomId, string playerName, TcpClient player)
    {
        Room? room = GetRoom(roomId);
        if (room == null) throw new Exception("Room not found");
        if (room.playerName[0] == null)
        {
            room.playerName[0] = playerName;
            room.player[0] = player;
            Server.Instance?.SendMessage(player, $"LOG|YOU_ENTERED|{roomId}");
            Server.Instance?.SendMessage(player, $"LOG|COLOR|WHITE");
            Server.Instance?.BroadcastMessage($"PLAYER_ENTERED|{room.id}");
        }
        else if (room.playerName[1] == null)
        {
            Console.WriteLine("MATCHED");
            room.playerName[1] = playerName;
            room.player[1] = player;
            Server.Instance?.SendMessage(player, $"LOG|YOU_ENTERED|{roomId}");
            Server.Instance?.SendMessage(player, $"LOG|COLOR|BLACK");
            Server.Instance?.BroadcastMessage($"PLAYER_ENTERED|{room.id}");
            Server.Instance?.SendMessage(room.player[0], $"LOG|MATCHED|{room.playerName[0]}|{room.playerName[1]}");
            Server.Instance?.SendMessage(room.player[1], $"LOG|MATCHED|{room.playerName[0]}|{room.playerName[1]}");
            TimerLoop(GetRoom(roomId));
            //매칭 됐다는 로그
        }
        else throw new Exception("Room is full");
    }
    public void StartTimer(Room room)
    {
        _ = TimerLoop(room);
    }
    async Task TimerLoop(Room room)
    {
        try
        {
            var token = room.timerToken.Token;

            while (!token.IsCancellationRequested)
            {
                await Task.Delay(1000, token);
                if (room.turn == "WHITE")
                {
                    room.whiteTime--;
                    Server.Instance.SendMessage(room.player[0], $"TIME|WHITE|{room.whiteTime}");
                    Server.Instance.SendMessage(room.player[1], $"TIME|WHITE|{room.whiteTime}");
                    if (room.whiteTime <= 0)
                    {
                        Server.Instance.SendMessage(room.player[0], $"END|BLACK");
                        Server.Instance.SendMessage(room.player[1], $"END|BLACK");
                        return;
                    }
                }
                else
                {
                    room.blackTime--;
                    Server.Instance.SendMessage(room.player[0], $"TIME|BLACK|{room.blackTime}");
                    Server.Instance.SendMessage(room.player[1], $"TIME|BLACK|{room.blackTime}");
                    if (room.whiteTime <= 0)
                    {
                        Server.Instance.SendMessage(room.player[0], $"END|WHITE");
                        Server.Instance.SendMessage(room.player[1], $"END|WHITE");
                        return;
                    }
                }
            }

        }
        catch(Exception ex)
        {
            Console.WriteLine("[HandleClientAsync ERROR]" + ex.ToString());
        }
    }
    public void RemoveRoom(string roomId)
    {
        Room? room = GetRoom(roomId);
        if (rooms.Contains(room))
        {
            room.timerToken.Cancel();
            rooms.Remove(room);
        }
    }
    public List<Room> GetRooms()
    {
        return rooms;
    }
    public Room? GetRoom(string id) => rooms.FirstOrDefault(r => r.id == id);
}