using System.Net.Http;
using System.Net.WebSockets;
using System.Text.Json;

namespace FakeSteam.Steam;

internal static class SteamUiBridge
{
    private static readonly HttpClient Http=new(new HttpClientHandler{AllowAutoRedirect=false});
    public static async Task<JsonElement?> Evaluate(string expression,CancellationToken cancellation,int timeoutMilliseconds=5000)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancellation);timeout.CancelAfter(timeoutMilliseconds);
        try{
            using var targets=JsonDocument.Parse(await Http.GetStringAsync("http://127.0.0.1:8080/json",timeout.Token));
            var target=targets.RootElement.EnumerateArray().FirstOrDefault(t=>t.TryGetProperty("title",out var title)&&title.GetString()=="SharedJSContext");
            if(target.ValueKind==JsonValueKind.Undefined||!target.TryGetProperty("webSocketDebuggerUrl",out var address))return null;
            var uri=new Uri(address.GetString()!);
            if(uri.Scheme!="ws"||!uri.IsLoopback||uri.Port!=8080)return null;
            using var socket=new ClientWebSocket();await socket.ConnectAsync(uri,timeout.Token);
            var request=JsonSerializer.SerializeToUtf8Bytes(new{id=1,method="Runtime.evaluate",@params=new{expression,returnByValue=true,awaitPromise=true}});
            await socket.SendAsync(new ArraySegment<byte>(request),WebSocketMessageType.Text,true,timeout.Token);
            while(true){
                using var buffer=new MemoryStream();WebSocketReceiveResult part;var bytes=new byte[8192];
                do{part=await socket.ReceiveAsync(new ArraySegment<byte>(bytes),timeout.Token);if(part.MessageType==WebSocketMessageType.Close)return null;buffer.Write(bytes,0,part.Count);if(buffer.Length>1024*1024)return null;}while(!part.EndOfMessage);
                using var response=JsonDocument.Parse(buffer.ToArray());var root=response.RootElement;
                if(!root.TryGetProperty("id",out var id)||id.GetInt32()!=1)continue;
                if(root.TryGetProperty("result",out var result)&&result.TryGetProperty("result",out var data)&&data.TryGetProperty("value",out var value)&&value.ValueKind==JsonValueKind.Object)
                    return value.Clone();
                return null;
            }
        }catch(Exception ex)when(ex is HttpRequestException or WebSocketException or OperationCanceledException or JsonException or InvalidOperationException or UriFormatException){return null;}
    }
}
