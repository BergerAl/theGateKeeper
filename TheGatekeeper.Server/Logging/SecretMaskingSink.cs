using Serilog.Core;
using Serilog.Events;
using Serilog.Parsing;
using System.Diagnostics;

namespace TheGateKeeper.Server.Logging
{
    /// <summary>
    /// Passes events on with masked secrets, exceptions included.
    /// </summary>
    internal sealed class SecretMaskingSink(ILogEventSink inner, SecretMasker masker) : ILogEventSink, IDisposable
    {
        private static readonly MessageTemplateParser s_parser = new();

        public void Emit(LogEvent logEvent)
        {
            var template = masker.Apply(logEvent.MessageTemplate.Text);
            inner.Emit(new LogEvent(
                logEvent.Timestamp,
                logEvent.Level,
                MaskException(logEvent.Exception),
                template == logEvent.MessageTemplate.Text ? logEvent.MessageTemplate : s_parser.Parse(template),
                logEvent.Properties.Select(property => new LogEventProperty(property.Key, MaskValue(property.Value))),
                logEvent.TraceId ?? default(ActivityTraceId),
                logEvent.SpanId ?? default(ActivitySpanId)));
        }

        public void Dispose() => (inner as IDisposable)?.Dispose();

        private LogEventPropertyValue MaskValue(LogEventPropertyValue value)
        {
            var text = value is ScalarValue { Value: string content } ? content : value.ToString();
            var masked = masker.Apply(text);
            return masked == text ? value : new ScalarValue(masked);
        }

        private Exception? MaskException(Exception? exception)
        {
            if (exception is null)
            {
                return null;
            }
            var text = exception.ToString();
            var masked = masker.Apply(text);
            return masked == text ? exception : new MaskedException(masker.Apply(exception.Message), masked);
        }

        private sealed class MaskedException(string message, string text) : Exception(message)
        {
            public override string ToString() => text;
        }
    }
}
