using DivCardTrader.Shared;
using System.Buffers;
using System.Buffers.Binary;
using System.Text;
using System.Text.Json;

/// <summary>
/// DivCardTrader's LECE HostRuleset bridge. Uses LocalExile Gateway's built-in
/// Client.OnRuleset / IClientChannel API and the same NMOD envelope used by QoL.
/// This replaces the external LocalExile.Client.ServerBridge package.
/// </summary>
internal sealed class DivCardTraderNativeBridge
{
    public const byte HostRulesetId = Client.DefaultRulesetId;
    public const uint EnvelopeMagic = 0x4E4D4F44; // "NMOD"
    public const ushort ProtocolVersion = 1;
    public const string SystemChannel = "__host";
    public const string ModChannel = DivCardTraderProtocol.ChannelName;
    public const string ClientHandshakeType = "ClientHandshake";
    public const string ServerHandshakeType = "ServerHandshake";
    public const string ToggleMessageType = "Toggle";
    public const string TradeControlMessageType = "TradeControl";
    public const string StatusMessageType = "Status";
    public const string TradeControlStatusMessageType = "TradeControlStatus";
    private const string GatewayBusDomainKey = "LocalExile.NativeMods.GatewayBus.v1";

    private static readonly JsonSerializerOptions WireJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private long _sequence;

    public async Task<bool> TryHandleRulesetAsync(
        IClientChannel channel,
        ReadOnlyMemory<byte> frame,
        Func<IClientChannel, string, string, Task<bool>> onMessage)
    {
        if (!TryDecodeEnvelope(frame.Span, out string envelopeChannel, out string messageType, out string payloadJson))
            return false;

        if (string.Equals(envelopeChannel, SystemChannel, StringComparison.Ordinal)
            && string.Equals(messageType, ClientHandshakeType, StringComparison.Ordinal))
        {
            if (ParseHasDivCardTrader(payloadJson) && !HasExternalGatewayBus())
            {
                await SendEnvelopeAsync(channel, SystemChannel, ServerHandshakeType,
                    SerializeServerHandshakeJson(), "DivCardTrader: LECE ServerHandshake").ConfigureAwait(false);
            }
            // Let other native server mods observe the host handshake as well.
            return false;
        }

        if (!string.Equals(envelopeChannel, ModChannel, StringComparison.OrdinalIgnoreCase))
            return false;

        return await onMessage(channel, messageType, payloadJson).ConfigureAwait(false);
    }

    public async Task SendAsync(
        IClientChannel channel,
        string messageType,
        object payload,
        string? log = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(channel);
        ArgumentException.ThrowIfNullOrWhiteSpace(messageType);
        ArgumentNullException.ThrowIfNull(payload);
        if (!channel.Connected || channel.Player.Closed || channel.Player.LeavingArea)
            return;

        byte[] json = JsonSerializer.SerializeToUtf8Bytes(payload, payload.GetType(), WireJsonOptions);
        await SendEnvelopeAsync(channel, ModChannel, messageType, Encoding.UTF8.GetString(json),
            log ?? $"DivCardTrader: {messageType}", cancellationToken).ConfigureAwait(false);
    }

    public static bool TryReadBoolean(string json, string propertyName, out bool value)
    {
        value = false;
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !TryGetPropertyIgnoreCase(document.RootElement, propertyName, out JsonElement property)
                || property.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                return false;
            value = property.GetBoolean();
            return true;
        }
        catch (JsonException) { return false; }
    }

    public void Clear() => Interlocked.Exchange(ref _sequence, 0);

    private async Task SendEnvelopeAsync(
        IClientChannel channel,
        string envelopeChannel,
        string messageType,
        string payloadJson,
        string log,
        CancellationToken cancellationToken = default)
    {
        if (!channel.Connected || channel.Player.Closed || channel.Player.LeavingArea)
            return;

        long sequence = Interlocked.Increment(ref _sequence);
        byte[] frame = EncodeEnvelope(envelopeChannel, messageType, payloadJson, sequence);
        try
        {
            await channel.SendRuleset(HostRulesetId, frame, log, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // Disconnects and transient ruleset-send errors must not interrupt game-state handling.
        }
    }

    private static bool ParseHasDivCardTrader(string json)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !TryGetPropertyIgnoreCase(document.RootElement, "installedMods", out JsonElement mods)
                || mods.ValueKind != JsonValueKind.Array)
                return false;
            foreach (JsonElement entry in mods.EnumerateArray())
            {
                if (entry.ValueKind == JsonValueKind.Object
                    && TryGetPropertyIgnoreCase(entry, "id", out JsonElement id)
                    && id.ValueKind == JsonValueKind.String
                    && string.Equals(id.GetString(), DivCardTraderProtocol.ModId, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        catch (JsonException) { }
        return false;
    }

    private static bool HasExternalGatewayBus()
    {
        if (AppDomain.CurrentDomain.GetData(GatewayBusDomainKey)
            is not System.Collections.Concurrent.ConcurrentDictionary<string, object> state)
            return false;
        if (!state.TryGetValue("participants", out object? raw)
            || raw is not System.Collections.Concurrent.ConcurrentDictionary<string, object[]> participants)
            return false;
        return !participants.IsEmpty;
    }

    private static string SerializeServerHandshakeJson()
    {
        var buffer = new ArrayBufferWriter<byte>(256);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("serverVersion", "LocalExile-3.29.3d");
            writer.WriteString("bridgeVersion", "1.3.0");
            writer.WriteNumber("protocolVersion", ProtocolVersion);
            writer.WriteNumber("hostRulesetId", HostRulesetId);
            writer.WriteNumber("preferredTransport", 1);
            writer.WriteStartArray("requiredMods");
            writer.WriteEndArray();
            writer.WriteStartArray("serverCapabilities");
            writer.WriteStringValue(ModChannel);
            writer.WriteEndArray();
            writer.WriteNull("expectedContentRowMapDigest");
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static bool TryGetPropertyIgnoreCase(JsonElement element, string propertyName, out JsonElement value)
    {
        if (element.TryGetProperty(propertyName, out value))
            return true;
        foreach (JsonProperty property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, propertyName, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }
        value = default;
        return false;
    }

    private byte[] EncodeEnvelope(string envelopeChannel, string messageType, string payloadJson, long sequence)
    {
        byte[] channelBytes = Encoding.UTF8.GetBytes(envelopeChannel);
        byte[] typeBytes = Encoding.UTF8.GetBytes(messageType);
        byte[] payloadBytes = Encoding.UTF8.GetBytes(payloadJson);
        if (channelBytes.Length > ushort.MaxValue || typeBytes.Length > ushort.MaxValue)
            throw new InvalidOperationException("DivCardTrader HostRuleset channel or message type is too long.");

        int totalLength = checked(4 + 2 + 2 + channelBytes.Length + 2 + typeBytes.Length + 4 + payloadBytes.Length + 8);
        byte[] buffer = new byte[totalLength];
        Span<byte> span = buffer;
        int offset = 0;
        BinaryPrimitives.WriteUInt32BigEndian(span.Slice(offset, 4), EnvelopeMagic);
        offset += 4;
        BinaryPrimitives.WriteUInt16BigEndian(span.Slice(offset, 2), ProtocolVersion);
        offset += 2;
        BinaryPrimitives.WriteUInt16BigEndian(span.Slice(offset, 2), (ushort)channelBytes.Length);
        offset += 2;
        channelBytes.CopyTo(span.Slice(offset, channelBytes.Length));
        offset += channelBytes.Length;
        BinaryPrimitives.WriteUInt16BigEndian(span.Slice(offset, 2), (ushort)typeBytes.Length);
        offset += 2;
        typeBytes.CopyTo(span.Slice(offset, typeBytes.Length));
        offset += typeBytes.Length;
        BinaryPrimitives.WriteUInt32BigEndian(span.Slice(offset, 4), (uint)payloadBytes.Length);
        offset += 4;
        payloadBytes.CopyTo(span.Slice(offset, payloadBytes.Length));
        offset += payloadBytes.Length;
        BinaryPrimitives.WriteInt64BigEndian(span.Slice(offset, 8), sequence);
        return buffer;
    }

    private static bool TryDecodeEnvelope(
        ReadOnlySpan<byte> frame,
        out string envelopeChannel,
        out string messageType,
        out string payloadJson)
    {
        envelopeChannel = string.Empty;
        messageType = string.Empty;
        payloadJson = string.Empty;
        if (frame.Length < 22) return false;

        int offset = 0;
        if (BinaryPrimitives.ReadUInt32BigEndian(frame.Slice(offset, 4)) != EnvelopeMagic) return false;
        offset += 4;
        if (BinaryPrimitives.ReadUInt16BigEndian(frame.Slice(offset, 2)) != ProtocolVersion) return false;
        offset += 2;

        ushort channelLength = BinaryPrimitives.ReadUInt16BigEndian(frame.Slice(offset, 2));
        offset += 2;
        if (offset + channelLength + 2 > frame.Length) return false;
        envelopeChannel = Encoding.UTF8.GetString(frame.Slice(offset, channelLength));
        offset += channelLength;

        ushort typeLength = BinaryPrimitives.ReadUInt16BigEndian(frame.Slice(offset, 2));
        offset += 2;
        if (offset + typeLength + 4 > frame.Length) return false;
        messageType = Encoding.UTF8.GetString(frame.Slice(offset, typeLength));
        offset += typeLength;

        uint payloadLength = BinaryPrimitives.ReadUInt32BigEndian(frame.Slice(offset, 4));
        offset += 4;
        if (payloadLength > int.MaxValue || offset + (long)payloadLength + 8 != frame.Length)
            return false;
        payloadJson = Encoding.UTF8.GetString(frame.Slice(offset, (int)payloadLength));
        return true;
    }
}
