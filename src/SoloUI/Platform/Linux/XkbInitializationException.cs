namespace SoloUI.Platform.Linux;

// XKB reports a null handle without a structured error reason. Keep that
// initialization failure distinct from malformed protocol data and loader errors.
internal sealed class XkbInitializationException(string message) : Exception(message);
