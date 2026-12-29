using System;

namespace vmPing.Configuration
{
    public enum CameraStreamMode
    {
        SnapshotHttp,
        Rtsp
    }

    public enum CameraPreset
    {
        Intelbras,
        CustomUrl
    }

    public class CameraConfig
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Name { get; set; } = string.Empty;
        public bool IsEnabled { get; set; } = true;
        public CameraStreamMode StreamMode { get; set; } = CameraStreamMode.SnapshotHttp;
        public CameraPreset Preset { get; set; } = CameraPreset.Intelbras;
        public string Host { get; set; } = string.Empty;
        public int HttpPort { get; set; } = 80;
        public int RtspPort { get; set; } = 554;
        public int Channel { get; set; } = 1;
        public string CustomSnapshotUrl { get; set; } = string.Empty;
        public string CustomRtspUrl { get; set; } = string.Empty;
        public string CustomRtspHdUrl { get; set; } = string.Empty;
        public string Username { get; set; } = string.Empty;
        public string Password { get; set; } = string.Empty;
        public int SnapshotIntervalSeconds { get; set; } = 3;
        public int FailureThreshold { get; set; } = 3;
        public bool AlertOnDown { get; set; } = true;

        public string ModeDisplayLabel => StreamMode == CameraStreamMode.SnapshotHttp
            ? $"Snapshot ({SnapshotIntervalSeconds}s)"
            : "RTSP";

        public string ShortModeBadge => StreamMode == CameraStreamMode.SnapshotHttp
            ? $"SNAP {SnapshotIntervalSeconds}s"
            : "RTSP";

        public string PresetDisplayLabel => Preset == CameraPreset.Intelbras
            ? "Intelbras"
            : "Custom URL";

        public string SafeAddress => GetSafeDisplayAddress();

        public void Normalize()
        {
            if (string.IsNullOrWhiteSpace(Id))
            {
                Id = Guid.NewGuid().ToString("N");
            }

            Name = (Name ?? string.Empty).Trim();
            Host = CleanHostInput(Host);
            CustomSnapshotUrl = (CustomSnapshotUrl ?? string.Empty).Trim();
            CustomRtspUrl = (CustomRtspUrl ?? string.Empty).Trim();
            CustomRtspHdUrl = (CustomRtspHdUrl ?? string.Empty).Trim();
            Username = (Username ?? string.Empty).Trim();
            Password ??= string.Empty;

            HttpPort = Math.Clamp(HttpPort <= 0 ? 80 : HttpPort, 1, 65535);
            RtspPort = Math.Clamp(RtspPort <= 0 ? 554 : RtspPort, 1, 65535);
            Channel = Math.Clamp(Channel <= 0 ? 1 : Channel, 1, 64);
            SnapshotIntervalSeconds = Math.Clamp(SnapshotIntervalSeconds <= 0 ? 3 : SnapshotIntervalSeconds, 1, 60);
            FailureThreshold = Math.Clamp(FailureThreshold <= 0 ? 3 : FailureThreshold, 1, 20);
        }

        public CameraConfig Clone()
        {
            return new CameraConfig
            {
                Id = Id,
                Name = Name,
                IsEnabled = IsEnabled,
                StreamMode = StreamMode,
                Preset = Preset,
                Host = Host,
                HttpPort = HttpPort,
                RtspPort = RtspPort,
                Channel = Channel,
                CustomSnapshotUrl = CustomSnapshotUrl,
                CustomRtspUrl = CustomRtspUrl,
                CustomRtspHdUrl = CustomRtspHdUrl,
                Username = Username,
                Password = Password,
                SnapshotIntervalSeconds = SnapshotIntervalSeconds,
                FailureThreshold = FailureThreshold,
                AlertOnDown = AlertOnDown
            };
        }

        public bool Validate(out string errorMessage)
        {
            Normalize();

            if (string.IsNullOrWhiteSpace(Name))
            {
                errorMessage = "Enter a camera name.";
                return false;
            }

            if (Preset == CameraPreset.Intelbras)
            {
                if (string.IsNullOrWhiteSpace(Host))
                {
                    errorMessage = "Enter a host or IP address.";
                    return false;
                }

                if (BuildSnapshotUri() == null && StreamMode == CameraStreamMode.SnapshotHttp)
                {
                    errorMessage = "Invalid HTTP host address.";
                    return false;
                }

                if (BuildRtspUri(highDefinition: false, includeCredentials: false) == null && StreamMode == CameraStreamMode.Rtsp)
                {
                    errorMessage = "Invalid RTSP host address.";
                    return false;
                }
            }
            else
            {
                if (StreamMode == CameraStreamMode.SnapshotHttp)
                {
                    Uri snapUri = BuildSnapshotUri();
                    if (snapUri == null
                        || (!string.Equals(snapUri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                            && !string.Equals(snapUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
                    {
                        errorMessage = "Enter a valid HTTP/HTTPS URL.";
                        return false;
                    }
                }
                else
                {
                    Uri rtspUri = BuildRtspUri(highDefinition: false, includeCredentials: false);
                    if (rtspUri == null || !string.Equals(rtspUri.Scheme, "rtsp", StringComparison.OrdinalIgnoreCase))
                    {
                        errorMessage = "Enter a valid rtsp:// URL.";
                        return false;
                    }

                    if (!string.IsNullOrWhiteSpace(CustomRtspHdUrl))
                    {
                        Uri hdUri = BuildRtspUri(highDefinition: true, includeCredentials: false);
                        if (hdUri == null || !string.Equals(hdUri.Scheme, "rtsp", StringComparison.OrdinalIgnoreCase))
                        {
                            errorMessage = "HD URL must start with rtsp://.";
                            return false;
                        }
                    }
                }
            }

            errorMessage = null;
            return true;
        }

        public Uri BuildSnapshotUri()
        {
            if (Preset == CameraPreset.Intelbras)
            {
                string host = FormatHostForUri(CleanHostInput(Host));
                if (string.IsNullOrEmpty(host))
                {
                    return null;
                }

                int port = Math.Clamp(HttpPort <= 0 ? 80 : HttpPort, 1, 65535);
                int channel = Math.Clamp(Channel <= 0 ? 1 : Channel, 1, 64);
                string portPart = port == 80 ? string.Empty : $":{port}";
                string raw = $"http://{host}{portPart}/cgi-bin/snapshot.cgi?channel={channel}";
                return Uri.TryCreate(raw, UriKind.Absolute, out Uri uri) ? uri : null;
            }

            string custom = (CustomSnapshotUrl ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(custom))
            {
                return null;
            }

            if (!custom.Contains("://", StringComparison.Ordinal))
            {
                custom = "http://" + custom;
            }

            if (!Uri.TryCreate(custom, UriKind.Absolute, out Uri parsed))
            {
                return null;
            }

            // Strip any embedded userinfo from the request URI so credentials go through HttpClient CredentialCache.
            if (!string.IsNullOrEmpty(parsed.UserInfo))
            {
                UriBuilder clean = new UriBuilder(parsed)
                {
                    UserName = string.Empty,
                    Password = string.Empty
                };
                return clean.Uri;
            }

            return parsed;
        }

        public Uri BuildRtspUri(bool highDefinition = false, bool includeCredentials = false)
        {
            string raw;
            if (Preset == CameraPreset.Intelbras)
            {
                string host = FormatHostForUri(CleanHostInput(Host));
                if (string.IsNullOrEmpty(host))
                {
                    return null;
                }

                int port = Math.Clamp(RtspPort <= 0 ? 554 : RtspPort, 1, 65535);
                int channel = Math.Clamp(Channel <= 0 ? 1 : Channel, 1, 64);
                int subtype = highDefinition ? 0 : 1;
                raw = $"rtsp://{host}:{port}/cam/realmonitor?channel={channel}&subtype={subtype}";
            }
            else
            {
                raw = highDefinition && !string.IsNullOrWhiteSpace(CustomRtspHdUrl)
                    ? CustomRtspHdUrl.Trim()
                    : (CustomRtspUrl ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(raw))
                {
                    return null;
                }

                if (!raw.Contains("://", StringComparison.Ordinal))
                {
                    raw = "rtsp://" + raw;
                }
            }

            if (!Uri.TryCreate(raw, UriKind.Absolute, out Uri parsed))
            {
                return null;
            }

            UriBuilder builder = new UriBuilder(parsed);
            if (includeCredentials)
            {
                (string user, string pass) = GetEffectiveCredentials();
                if (!string.IsNullOrEmpty(user))
                {
                    builder.UserName = Uri.EscapeDataString(user);
                    builder.Password = Uri.EscapeDataString(pass ?? string.Empty);
                }
            }
            else
            {
                builder.UserName = string.Empty;
                builder.Password = string.Empty;
            }

            return builder.Uri;
        }

        public (string Username, string Password) GetEffectiveCredentials()
        {
            if (!string.IsNullOrEmpty(Username) || !string.IsNullOrEmpty(Password))
            {
                return (Username ?? string.Empty, Password ?? string.Empty);
            }

            string candidateUrl = StreamMode == CameraStreamMode.SnapshotHttp
                ? CustomSnapshotUrl
                : CustomRtspUrl;

            if (!string.IsNullOrWhiteSpace(candidateUrl)
                && Uri.TryCreate(candidateUrl.Trim(), UriKind.Absolute, out Uri uri)
                && !string.IsNullOrEmpty(uri.UserInfo))
            {
                int colon = uri.UserInfo.IndexOf(':');
                if (colon >= 0)
                {
                    string u = Uri.UnescapeDataString(uri.UserInfo.Substring(0, colon));
                    string p = Uri.UnescapeDataString(uri.UserInfo.Substring(colon + 1));
                    return (u, p);
                }

                return (Uri.UnescapeDataString(uri.UserInfo), string.Empty);
            }

            return (string.Empty, string.Empty);
        }

        public string GetSafeDisplayAddress()
        {
            if (Preset == CameraPreset.Intelbras)
            {
                string host = CleanHostInput(Host);
                if (string.IsNullOrEmpty(host))
                {
                    return "—";
                }

                int ch = Math.Clamp(Channel <= 0 ? 1 : Channel, 1, 64);
                if (StreamMode == CameraStreamMode.SnapshotHttp && HttpPort != 80 && HttpPort > 0)
                {
                    return $"{host}:{HttpPort} · CH {ch}";
                }

                if (StreamMode == CameraStreamMode.Rtsp && RtspPort != 554 && RtspPort > 0)
                {
                    return $"{host}:{RtspPort} · CH {ch}";
                }

                return $"{host} · CH {ch}";
            }

            Uri uri = StreamMode == CameraStreamMode.SnapshotHttp
                ? BuildSnapshotUri()
                : BuildRtspUri(highDefinition: false, includeCredentials: false);
            if (uri == null)
            {
                return "Custom URL";
            }

            return uri.IsDefaultPort ? uri.Host : $"{uri.Host}:{uri.Port}";
        }

        public string GetSafePreviewUrl()
        {
            Uri uri = StreamMode == CameraStreamMode.SnapshotHttp
                ? BuildSnapshotUri()
                : BuildRtspUri(highDefinition: false, includeCredentials: false);
            if (uri == null)
            {
                return string.Empty;
            }

            string clean = uri.GetComponents(UriComponents.SchemeAndServer | UriComponents.PathAndQuery, UriFormat.Unescaped);
            if (StreamMode == CameraStreamMode.Rtsp && !string.IsNullOrWhiteSpace(Username))
            {
                return clean.Replace("rtsp://", $"rtsp://{Username}:***@", StringComparison.OrdinalIgnoreCase);
            }

            return clean;
        }

        public static string CleanHostInput(string input)
        {
            if (string.IsNullOrWhiteSpace(input))
            {
                return string.Empty;
            }

            string value = input.Trim();
            if (value.Contains("://", StringComparison.Ordinal) && Uri.TryCreate(value, UriKind.Absolute, out Uri uri))
            {
                return uri.Host;
            }

            int slashIndex = value.IndexOf('/');
            if (slashIndex >= 0)
            {
                value = value.Substring(0, slashIndex);
            }

            return value.Trim();
        }

        private static string FormatHostForUri(string host)
        {
            if (string.IsNullOrEmpty(host))
            {
                return string.Empty;
            }

            if (host.Contains(':') && !host.StartsWith("[", StringComparison.Ordinal))
            {
                return $"[{host}]";
            }

            return host;
        }
    }
}
