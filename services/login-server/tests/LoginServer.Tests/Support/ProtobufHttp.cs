using System.Net.Http.Headers;
using Google.Protobuf;
using MyGame.LoginServer.Protobuf;

namespace MyGame.LoginServer.Tests.Support;

internal static class ProtobufHttp
{
    public static ByteArrayContent ToContent(IMessage message) => ToContent(message.ToByteArray());

    public static ByteArrayContent ToContent(byte[] bytes)
    {
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue(ProtobufMediaType.Value);
        return content;
    }

    public static async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken cancellationToken)
        where T : IMessage<T>, new()
    {
        var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        return new MessageParser<T>(() => new T()).ParseFrom(bytes);
    }
}
