namespace Vitarish.Intelligence.Contracts;

public static class IntelligenceApiRoutes
{
    public const string Base = "/api/modules/intelligence";
    public const string Responder = "/responder";
    public const string ResponderStream = "/responder/stream";
    public const string Transcription = "/transcription";
    public const string TranscriptionStream = "/transcription/stream";
    public const string LiveTranscription = "/transcription/live";
    public const string LiveTranscriptionCapabilities = LiveTranscription + "/capabilities";
    public const string Rewrite = "/rewrite";
    public const string RewriteStream = "/rewrite/stream";
    public const string AgentConversation = "/agent-conversations";
    public const string Voice = AgentConversation + VoiceProtocol.RouteSuffix;
    public const string AgentConversationStream = AgentConversation + "/stream";
    public const string AgentConversationCapabilities = AgentConversation + "/capabilities";
    public const string Memory = "/memory";
    public const string MemoryItem = "/memory/{itemId}";
    public const string InternalAgentToolExecution = "/internal/agent/tools/execute";
}
