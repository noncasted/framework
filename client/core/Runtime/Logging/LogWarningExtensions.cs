using System;
using UnityEngine;

namespace Internal;

// Warning of a log: the level is checked before the template is formatted, so a level that is off costs one check and
// allocates nothing (the arguments are generic: no boxing).
public static class LogWarningExtensions
{
    extension(ILog log)
    {
        [HideInCallstack]
        public void Warning(string template)
        {
            if (log.IsEnabled(LogLevel.Warning))
                log.Write(LogLevel.Warning, template, LogTemplate.Format(template), null);
        }

        [HideInCallstack]
        public void Warning<T1>(string template, T1 a)
        {
            if (log.IsEnabled(LogLevel.Warning))
                log.Write(LogLevel.Warning, template, LogTemplate.Format(template, a), null);
        }

        [HideInCallstack]
        public void Warning<T1,T2>(string template, T1 a, T2 b)
        {
            if (log.IsEnabled(LogLevel.Warning))
                log.Write(LogLevel.Warning, template, LogTemplate.Format(template, a, b), null);
        }

        [HideInCallstack]
        public void Warning<T1,T2,T3>(string template, T1 a, T2 b, T3 c)
        {
            if (log.IsEnabled(LogLevel.Warning))
                log.Write(LogLevel.Warning, template, LogTemplate.Format(template, a, b, c), null);
        }

        [HideInCallstack]
        public void Warning<T1,T2,T3,T4>(string template, T1 a, T2 b, T3 c, T4 d)
        {
            if (log.IsEnabled(LogLevel.Warning))
                log.Write(LogLevel.Warning, template, LogTemplate.Format(template, a, b, c, d), null);
        }

        [HideInCallstack]
        public void Warning(Exception exception, string template)
        {
            if (log.IsEnabled(LogLevel.Warning))
                log.Write(LogLevel.Warning, template, LogTemplate.Format(template), exception);
        }

        [HideInCallstack]
        public void Warning<T1>(Exception exception, string template, T1 a)
        {
            if (log.IsEnabled(LogLevel.Warning))
                log.Write(LogLevel.Warning, template, LogTemplate.Format(template, a), exception);
        }

        [HideInCallstack]
        public void Warning<T1,T2>(Exception exception, string template, T1 a, T2 b)
        {
            if (log.IsEnabled(LogLevel.Warning))
                log.Write(LogLevel.Warning, template, LogTemplate.Format(template, a, b), exception);
        }

        [HideInCallstack]
        public void Warning<T1,T2,T3>(Exception exception, string template, T1 a, T2 b, T3 c)
        {
            if (log.IsEnabled(LogLevel.Warning))
                log.Write(LogLevel.Warning, template, LogTemplate.Format(template, a, b, c), exception);
        }

        [HideInCallstack]
        public void Warning<T1,T2,T3,T4>(Exception exception, string template, T1 a, T2 b, T3 c, T4 d)
        {
            if (log.IsEnabled(LogLevel.Warning))
                log.Write(LogLevel.Warning, template, LogTemplate.Format(template, a, b, c, d), exception);
        }
    }
}
