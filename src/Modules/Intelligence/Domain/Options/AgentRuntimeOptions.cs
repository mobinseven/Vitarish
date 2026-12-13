namespace Vitarish.Intelligence.Domain.Options;

public sealed class AgentRuntimeOptions
{
    /// <summary>
    /// The model the agent runtime's provider serves. Agents fall back to
    /// <see cref="AiOptions.DefaultResponseModel"/> when it is not set.
    /// </summary>
    public const string ModelConfigurationKey = "Vitarish:Intelligence:AgentRuntime:Model";

    public string BaseUrl { get; set; } = "http://localhost:3003";
    public string ToolCallbackUrl { get; set; } = "http://localhost:5000/api/modules/intelligence/internal/agent/tools/execute";
    public string SharedSecret { get; set; } = string.Empty;
    public VoicePilotOptions Voice { get; set; } = new();

    // The Compose runtime shares Main's machine. Remote runtime links require TLS.
    public bool HasValidVoiceConfiguration() =>
        !Voice.Enabled ||
        Voice.Port is > 0 and <= 65535 &&
        !string.IsNullOrWhiteSpace(SharedSecret) &&
        Voice.HasValidScope() &&
        Uri.TryCreate(BaseUrl, UriKind.Absolute, out Uri? runtime) &&
        runtime.UserInfo.Length == 0 && runtime.Query.Length == 0 && runtime.Fragment.Length == 0 &&
        (runtime.Scheme == Uri.UriSchemeHttps ||
            runtime.Scheme == Uri.UriSchemeHttp && (runtime.IsLoopback || runtime.Host == "agent-runtime"));
}

public sealed class VoicePilotOptions
{
    public bool Enabled { get; set; }
    public bool SpokenConfirmation { get; set; }
    public int Port { get; set; } = 3004;
    public string Origin { get; set; } = string.Empty;
    public VoiceParticipant[] Participants { get; set; } = [];

    public bool AllClinicOwners { get; set; }
    public string ClinicBaseDomain { get; set; } = string.Empty;

    internal bool HasValidScope() => AllClinicOwners
        ? Uri.CheckHostName(ClinicBaseDomain) == UriHostNameType.Dns &&
          ClinicBaseDomain.Contains('.') && !ClinicBaseDomain.EndsWith('.') &&
          !ClinicBaseDomain.EndsWith(".invalid", StringComparison.OrdinalIgnoreCase)
        : Participants.Length > 0 &&
        Participants.All(p => !string.IsNullOrWhiteSpace(p.Practice) && !string.IsNullOrWhiteSpace(p.User)) &&
        Uri.TryCreate(Origin, UriKind.Absolute, out Uri? origin) &&
        (origin.Scheme == Uri.UriSchemeHttps || origin.Scheme == Uri.UriSchemeHttp && origin.IsLoopback) &&
        origin.GetLeftPart(UriPartial.Authority).Equals(Origin, StringComparison.OrdinalIgnoreCase) &&
        origin.UserInfo.Length == 0 && !origin.Host.EndsWith(".invalid", StringComparison.OrdinalIgnoreCase);

    public bool AllowsOrigin(string origin, string requestHost)
    {
        if (string.IsNullOrEmpty(origin)) return false;
        if (!AllClinicOwners) return string.Equals(origin, Origin, StringComparison.OrdinalIgnoreCase);
        // Bind the browser to the same single-label clinic host served by the HTTPS ingress.
        int separator = requestHost.IndexOf('.');
        return separator > 0 && Uri.CheckHostName(requestHost) == UriHostNameType.Dns &&
            requestHost[(separator + 1)..].Equals(ClinicBaseDomain, StringComparison.OrdinalIgnoreCase) &&
            origin.Equals($"{Uri.UriSchemeHttps}://{requestHost}", StringComparison.OrdinalIgnoreCase);
    }

    public bool Allows(string practice, string user) =>
        Enabled && !string.IsNullOrWhiteSpace(practice) && !string.IsNullOrWhiteSpace(user) &&
        (AllClinicOwners || Participants.Any(entry => entry.Practice == practice && entry.User == user));
}

public sealed class VoiceParticipant
{
    public string Practice { get; set; } = string.Empty;
    public string User { get; set; } = string.Empty;
}
