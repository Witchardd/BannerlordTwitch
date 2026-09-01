using System;
using System.ComponentModel;
using System.Diagnostics;
using BannerlordTwitch.Util;
using Microsoft.Owin.Logging;

namespace BLTOverlay
{
    public class LoggerFactory : ILoggerFactory
    {
        public Microsoft.Owin.Logging.ILogger Create(string name)
        {
            return new Logger(name);
        }

        private class Logger : Microsoft.Owin.Logging.ILogger
        {
            private readonly string name;

            internal Logger(string name)
            {
                this.name = name;
            }

            public bool WriteCore(TraceEventType eventType, int eventId, object state, Exception exception, Func<object, Exception, string> formatter)
            {
                // According to docs http://katanaproject.codeplex.com/SourceControl/latest#src/Microsoft.Owin/Logging/ILogger.cs
                // "To check IsEnabled call WriteCore with only TraceEventType and check the return value, no event will be written."
                if (state == null)
                {
                    return true;
                }
                string message = formatter(state, exception);
                if (ShouldIgnore(message, exception))
                {
                    return true;
                }
                var level = eventType switch
                {
                    TraceEventType.Critical => Log.Level.Critical,
                    TraceEventType.Error => Log.Level.Error,
                    TraceEventType.Warning => Log.Level.Warning,
                    TraceEventType.Information => Log.Level.Information,
                    _ => Log.Level.Trace
                };
                Log.LogMessage(level, $"[{name}]" + message);
                return true;
            }

            private bool ShouldIgnore(string message, Exception exception)
            {
                if (string.IsNullOrWhiteSpace(message))
                {
                    return false;
                }

                bool isListenerDisconnect =
                    name?.IndexOf("OwinHttpListener", StringComparison.OrdinalIgnoreCase) >= 0
                    && message.IndexOf("The specified network name is no longer available", StringComparison.OrdinalIgnoreCase) >= 0;

                if (!isListenerDisconnect)
                {
                    return false;
                }

                return exception is Win32Exception
                    || exception?.GetBaseException() is Win32Exception
                    || message.IndexOf("Win32Exception", StringComparison.OrdinalIgnoreCase) >= 0;
            }
        }
    }
}
