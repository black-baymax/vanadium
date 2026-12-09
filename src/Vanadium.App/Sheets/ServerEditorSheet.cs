using CuiSharp;
using ServiceLib.Enums;
using ServiceLib.Models.Entities;
using Vanadium.App.Components;
using Vanadium.App.Shell;
using Vanadium.App.State;

namespace Vanadium.App.Sheets;

public sealed class ServerEditorSheet
{
    private static readonly EConfigType[] SupportedProtocols =
    [
        EConfigType.VLESS,
        EConfigType.VMess,
        EConfigType.Trojan,
        EConfigType.Shadowsocks,
        EConfigType.Hysteria2,
        EConfigType.TUIC,
        EConfigType.WireGuard,
        EConfigType.SOCKS,
        EConfigType.HTTP,
        EConfigType.Anytls,
        EConfigType.Naive,
        EConfigType.MASQUE,
        EConfigType.Custom,
    ];

    private static readonly string[] ProtocolNames = SupportedProtocols.Select(p => p.ToString()).ToArray();
    private static readonly string[] Networks = ["raw", "ws", "grpc", "xhttp", "httpupgrade", "kcp"];
    private static readonly string[] Securities = ["none", "tls", "reality"];
    private static readonly string[] Fingerprints = ["", "chrome", "firefox", "safari", "ios", "android", "edge", "random", "randomized"];
    private static readonly string[] SsMethods = ["2022-blake3-aes-128-gcm", "2022-blake3-aes-256-gcm", "aes-256-gcm", "aes-128-gcm", "chacha20-ietf-poly1305"];
    private static readonly string[] CongestionModes = ["bbr", "cubic", "new_reno"];

    private bool _open;
    private ProfileItem? _editing;
    private string? _validationError;

    private int _protocolIdx;
    private string _remarks = string.Empty;
    private string _address = string.Empty;
    private string _portText = "443";
    private string _password = string.Empty;
    private string _username = string.Empty;
    private string _subId = string.Empty;
    private int _networkIdx;
    private string _host = string.Empty;
    private string _path = string.Empty;
    private string _xhttpMode = "auto";
    private int _securityIdx;
    private string _sni = string.Empty;
    private string _alpn = string.Empty;
    private int _fingerprintIdx;
    private bool _allowInsecure;
    private string _publicKey = string.Empty;
    private string _shortId = string.Empty;
    private string _spiderX = string.Empty;

    // Protocol extras
    private string _flow = string.Empty;
    private string _alterId = "0";
    private string _vmessSecurity = "auto";
    private int _ssMethodIdx;
    private string _salamanderPass = string.Empty;
    private string _upMbps = "50";
    private string _downMbps = "200";
    private string _portsRange = string.Empty;
    private int _tuicCongestionIdx;
    private string _wgPrivateKey = string.Empty;
    private string _wgAddress = "10.0.0.2/32";
    private string _wgMtu = "1420";
    private string _wgReserved = string.Empty;

    public bool IsOpen => _open;

    public void Open(ProfileItem item)
    {
        _editing = item;
        _validationError = null;
        _protocolIdx = Math.Max(0, Array.IndexOf(SupportedProtocols, item.ConfigType));
        _remarks = item.Remarks ?? string.Empty;
        _address = item.Address ?? string.Empty;
        _portText = (item.Port > 0 ? item.Port : 443).ToString();
        _password = item.Password ?? string.Empty;
        _username = item.Username ?? string.Empty;
        _subId = item.Subid ?? string.Empty;

        var net = string.IsNullOrEmpty(item.Network) ? "raw" : item.Network;
        _networkIdx = Math.Max(0, Array.IndexOf(Networks, net));
        var transportExtra = item.GetTransportExtra();
        _host = transportExtra.Host ?? string.Empty;
        _path = transportExtra.Path ?? transportExtra.GrpcServiceName ?? string.Empty;
        _xhttpMode = transportExtra.XhttpMode ?? "auto";

        var sec = string.IsNullOrEmpty(item.StreamSecurity) ? "none" : item.StreamSecurity;
        _securityIdx = Math.Max(0, Array.IndexOf(Securities, sec));
        _sni = item.Sni ?? string.Empty;
        _alpn = item.Alpn ?? string.Empty;
        _fingerprintIdx = Math.Max(0, Array.IndexOf(Fingerprints, item.Fingerprint ?? string.Empty));
        _allowInsecure = item.GetAllowInsecure();
        _publicKey = item.PublicKey ?? string.Empty;
        _shortId = item.ShortId ?? string.Empty;
        _spiderX = item.SpiderX ?? string.Empty;

        var protoExtra = item.GetProtocolExtra();
        _flow = protoExtra.Flow ?? string.Empty;
        _alterId = protoExtra.AlterId ?? "0";
        _vmessSecurity = protoExtra.VmessSecurity ?? "auto";
        _ssMethodIdx = Math.Max(0, Array.IndexOf(SsMethods, protoExtra.SsMethod ?? "aes-256-gcm"));
        _salamanderPass = protoExtra.SalamanderPass ?? string.Empty;
        _upMbps = (protoExtra.UpMbps ?? 50).ToString();
        _downMbps = (protoExtra.DownMbps ?? 200).ToString();
        _portsRange = protoExtra.Ports ?? string.Empty;
        _tuicCongestionIdx = Math.Max(0, Array.IndexOf(CongestionModes, protoExtra.CongestionControl ?? "bbr"));
        _wgPrivateKey = item.Password ?? string.Empty;
        _wgAddress = protoExtra.WgInterfaceAddress ?? "10.0.0.2/32";
        _wgMtu = (protoExtra.WgMtu ?? 1420).ToString();
        _wgReserved = protoExtra.WgReserved ?? string.Empty;

        _open = true;
    }

    public void Close()
    {
        _open = false;
    }

    public bool TryBuildValidatedItem(out ProfileItem? result, out string error)
    {
        if (string.IsNullOrWhiteSpace(_address))
        {
            result = null;
            error = "Server address is required.";
            return false;
        }

        if (!int.TryParse(_portText.Trim(), out var port) || port is < 1 or > 65535)
        {
            result = null;
            error = "Port must be between 1 and 65535.";
            return false;
        }

        var proto = SupportedProtocols[_protocolIdx];
        var item = _editing ?? new ProfileItem();
        item.ConfigType = proto;
        item.Remarks = string.IsNullOrWhiteSpace(_remarks) ? $"{_address.Trim()}:{port}" : _remarks.Trim();
        item.Address = _address.Trim();
        item.Port = port;
        item.Password = proto == EConfigType.WireGuard ? _wgPrivateKey.Trim() : _password.Trim();
        item.Username = _username.Trim();
        item.Subid = _subId;
        item.Network = Networks[_networkIdx];
        item.StreamSecurity = Securities[_securityIdx];
        item.Sni = _sni.Trim();
        item.Alpn = _alpn.Trim();
        item.Fingerprint = Fingerprints[_fingerprintIdx];
        item.AllowInsecure = _allowInsecure ? "true" : "false";
        item.PublicKey = _publicKey.Trim();
        item.ShortId = _shortId.Trim();
        item.SpiderX = _spiderX.Trim();

        item.SetTransportExtra(item.GetTransportExtra() with
        {
            Host = _host.Trim(),
            Path = _path.Trim(),
            GrpcServiceName = item.Network == "grpc" ? _path.Trim() : item.GetTransportExtra().GrpcServiceName,
            XhttpMode = _xhttpMode.Trim(),
        });

        item.SetProtocolExtra(item.GetProtocolExtra() with
        {
            Flow = _flow.Trim(),
            AlterId = _alterId.Trim(),
            VmessSecurity = _vmessSecurity.Trim(),
            SsMethod = SsMethods[_ssMethodIdx],
            SalamanderPass = _salamanderPass.Trim(),
            UpMbps = int.TryParse(_upMbps, out var up) ? up : null,
            DownMbps = int.TryParse(_downMbps, out var down) ? down : null,
            Ports = _portsRange.Trim(),
            CongestionControl = CongestionModes[_tuicCongestionIdx],
            WgPublicKey = _publicKey.Trim(),
            WgInterfaceAddress = _wgAddress.Trim(),
            WgMtu = int.TryParse(_wgMtu, out var mtu) ? mtu : 1420,
            WgReserved = _wgReserved.Trim(),
        });

        result = item;
        error = string.Empty;
        return true;
    }

    public bool Draw(Ui ui, AppShell shell, IBackendBridge bridge, out bool saved)
    {
        saved = false;
        if (!_open)
        {
            return false;
        }

        var protocol = SupportedProtocols[_protocolIdx];
        var title = string.IsNullOrEmpty(_editing?.IndexId) ? $"New {protocol} Server" : $"Edit {protocol} Server";

        using (var sheet = ui.Sheet(title, ref _open, new SheetOpts
        {
            Side = Side.Right,
            Size = 510f,
            Description = "Configure protocol, transport, and TLS/Reality security parameters.",
        }))
        {
            if (sheet.Open)
            {
                if (!string.IsNullOrEmpty(_validationError))
                {
                    ui.Alert(_validationError, new AlertOpts { Tone = Tone.Danger, Dismissible = false });
                }

                using (ui.Scroll(new ScrollOpts { Id = "srv-editor-scroll", Width = Size.Fill, Height = Size.Fill, Gap = 12 }))
                {
                    var glass = shell.Preferences.EnableGradients && shell.Preferences.EnableGlassCards;

                    ui.DrawGlassCard("ed-identity", shell.Washes, glass, cardUi =>
                    {
                        cardUi.Text("IDENTITY & ENDPOINT", new TextOpts { Font = Font.Medium, Size = 11f, Color = Color.TextMuted });
                        cardUi.Select("ed-proto", ProtocolNames, ref _protocolIdx, new SelectOpts { Label = "Protocol", Width = Size.Fill });
                        cardUi.Input("ed-remarks", ref _remarks, new InputOpts { Label = "Remarks", Placeholder = "e.g. Europe West", Width = Size.Fill });

                        using (cardUi.Row(new Box { Width = Size.Fill, Gap = 8 }))
                        {
                            cardUi.Input("ed-address", ref _address, new InputOpts { Label = "Address", Placeholder = "example.com", Width = Size.Fill });
                            cardUi.Input("ed-port", ref _portText, new InputOpts { Label = "Port", Placeholder = "443", Width = Size.Px(105) });
                        }

                        if (protocol != EConfigType.WireGuard)
                        {
                            var secretLabel = protocol is EConfigType.VLESS or EConfigType.VMess ? "UUID" : "Password / Key";
                            cardUi.Input("ed-password", ref _password, new InputOpts { Label = secretLabel, Width = Size.Fill });
                        }

                        if (protocol is EConfigType.SOCKS or EConfigType.HTTP or EConfigType.TUIC or EConfigType.Naive)
                        {
                            cardUi.Input("ed-username", ref _username, new InputOpts { Label = "Username / UUID", Width = Size.Fill });
                        }
                    });

                    ui.DrawGlassCard("ed-proto-extras", shell.Washes, glass, cardUi =>
                    {
                        cardUi.Text($"{protocol} PARAMETERS", new TextOpts { Font = Font.Medium, Size = 11f, Color = Color.TextMuted });
                        DrawProtocolExtras(cardUi, protocol);
                    });

                    if (protocol is EConfigType.VLESS or EConfigType.VMess or EConfigType.Trojan or EConfigType.Shadowsocks or EConfigType.Anytls)
                    {
                        ui.DrawGlassCard("ed-transport", shell.Washes, glass, cardUi =>
                        {
                            cardUi.Text("TRANSPORT & TLS / REALITY", new TextOpts { Font = Font.Medium, Size = 11f, Color = Color.TextMuted });
                            using (cardUi.Row(new Box { Width = Size.Fill, Gap = 8 }))
                            {
                                cardUi.Select("ed-net", Networks, ref _networkIdx, new SelectOpts { Label = "Network", Width = Size.Fill });
                                cardUi.Select("ed-sec", Securities, ref _securityIdx, new SelectOpts { Label = "Security", Width = Size.Fill });
                            }

                            cardUi.Input("ed-host", ref _host, new InputOpts { Label = "Host / Authority", Width = Size.Fill });
                            cardUi.Input("ed-path", ref _path, new InputOpts { Label = "Path / Service Name", Width = Size.Fill });

                            if (Securities[_securityIdx] != "none")
                            {
                                cardUi.Input("ed-sni", ref _sni, new InputOpts { Label = "SNI", Width = Size.Fill });
                                using (cardUi.Row(new Box { Width = Size.Fill, Gap = 8 }))
                                {
                                    cardUi.Input("ed-alpn", ref _alpn, new InputOpts { Label = "ALPN", Placeholder = "h2,http/1.1", Width = Size.Fill });
                                    cardUi.Select("ed-fp", Fingerprints, ref _fingerprintIdx, new SelectOpts { Label = "uTLS Fingerprint", Width = Size.Fill });
                                }

                                cardUi.Switch("Allow insecure TLS", ref _allowInsecure);
                            }

                            if (Securities[_securityIdx] == "reality")
                            {
                                cardUi.Input("ed-pbk", ref _publicKey, new InputOpts { Label = "Reality Public Key", Width = Size.Fill });
                                using (cardUi.Row(new Box { Width = Size.Fill, Gap = 8 }))
                                {
                                    cardUi.Input("ed-sid", ref _shortId, new InputOpts { Label = "Short ID", Width = Size.Fill });
                                    cardUi.Input("ed-spx", ref _spiderX, new InputOpts { Label = "SpiderX", Width = Size.Fill });
                                }
                            }
                        });
                    }
                }

                ui.Separator();
                using (ui.Row(new Box { Width = Size.Fill, PadTop = 8, Gap = 8, Justify = Justify.End }))
                {
                    if (ui.Button("Cancel", new ButtonOpts { Variant = ButtonVariant.Outline }))
                    {
                        _open = false;
                    }

                    if (ui.Button("Save Server", new ButtonOpts { Variant = ButtonVariant.Primary, Icon = Icons.Check }))
                    {
                        if (TryBuildValidatedItem(out var item, out var err) && item is not null)
                        {
                            _validationError = null;
                            _ = bridge.SaveServerAsync(item);
                            saved = true;
                            _open = false;
                        }
                        else
                        {
                            _validationError = err;
                        }
                    }
                }
            }
        }

        return _open;
    }

    private void DrawProtocolExtras(Ui ui, EConfigType protocol)
    {
        switch (protocol)
        {
            case EConfigType.VLESS:
                ui.Input("ed-flow", ref _flow, new InputOpts { Label = "Flow", Placeholder = "xtls-rprx-vision", Width = Size.Fill });
                break;
            case EConfigType.VMess:
                using (ui.Row(new Box { Width = Size.Fill, Gap = 8 }))
                {
                    ui.Input("ed-aid", ref _alterId, new InputOpts { Label = "AlterId", Width = Size.Px(100) });
                    ui.Input("ed-vsec", ref _vmessSecurity, new InputOpts { Label = "Security", Placeholder = "auto", Width = Size.Fill });
                }
                break;
            case EConfigType.Shadowsocks:
                ui.Select("ed-ss-method", SsMethods, ref _ssMethodIdx, new SelectOpts { Label = "Cipher Method", Width = Size.Fill });
                break;
            case EConfigType.Hysteria2:
                ui.Input("ed-hy-salamander", ref _salamanderPass, new InputOpts { Label = "Obfs Password (Salamander)", Width = Size.Fill });
                using (ui.Row(new Box { Width = Size.Fill, Gap = 8 }))
                {
                    ui.Input("ed-hy-up", ref _upMbps, new InputOpts { Label = "Up Mbps", Width = Size.Fill });
                    ui.Input("ed-hy-down", ref _downMbps, new InputOpts { Label = "Down Mbps", Width = Size.Fill });
                    ui.Input("ed-hy-ports", ref _portsRange, new InputOpts { Label = "Port Hopping", Width = Size.Fill });
                }
                ui.Input("ed-sni-hy", ref _sni, new InputOpts { Label = "SNI", Width = Size.Fill });
                ui.Switch("Allow insecure TLS", ref _allowInsecure);
                break;
            case EConfigType.TUIC:
                ui.Select("ed-tuic-cc", CongestionModes, ref _tuicCongestionIdx, new SelectOpts { Label = "Congestion Control", Width = Size.Fill });
                ui.Input("ed-sni-tuic", ref _sni, new InputOpts { Label = "SNI", Width = Size.Fill });
                ui.Input("ed-alpn-tuic", ref _alpn, new InputOpts { Label = "ALPN", Width = Size.Fill });
                break;
            case EConfigType.WireGuard:
                ui.Input("ed-wg-priv", ref _wgPrivateKey, new InputOpts { Label = "Private Key", Width = Size.Fill });
                ui.Input("ed-wg-pub", ref _publicKey, new InputOpts { Label = "Peer Public Key", Width = Size.Fill });
                using (ui.Row(new Box { Width = Size.Fill, Gap = 8 }))
                {
                    ui.Input("ed-wg-addr", ref _wgAddress, new InputOpts { Label = "Local Address", Width = Size.Fill });
                    ui.Input("ed-wg-mtu", ref _wgMtu, new InputOpts { Label = "MTU", Width = Size.Px(90) });
                }
                ui.Input("ed-wg-res", ref _wgReserved, new InputOpts { Label = "Reserved (e.g. 0,0,0)", Width = Size.Fill });
                break;
            default:
                ui.Text($"Standard endpoint & credentials apply for {protocol}.", new TextOpts { Size = 12f, Color = Color.TextSecondary });
                break;
        }
    }
}
