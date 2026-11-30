// Members that newer .NET provides and .NET Framework 4.8 lacks. Each keeps the newer name, so call sites stay unchanged.

using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace System.Runtime.CompilerServices
{
    /// <summary>The compiler requires this type for records and init-only properties.</summary>
    internal static class IsExternalInit { }
}

namespace System.Collections.Generic
{
    internal static class KeyValuePairPolyfills
    {
        public static void Deconstruct<TKey, TValue>(this KeyValuePair<TKey, TValue> pair, out TKey key, out TValue value)
        {
            key = pair.Key;
            value = pair.Value;
        }
    }
}

namespace System
{
    internal static class StringPolyfills
    {
        public static bool Contains(this string text, string value, StringComparison comparison) => text.IndexOf(value, comparison) >= 0;

        public static string ReplaceLineEndings(this string text, string replacement) =>
            Regex.Replace(text, @"\r\n|[\r\n\f\u0085\u2028\u2029]", _ => replacement);
    }
}

namespace System.Threading.Tasks
{
    /// <summary>A completion source for a task without a result.</summary>
    internal sealed class TaskCompletionSource : TaskCompletionSource<bool>
    {
        public TaskCompletionSource() { }

        public TaskCompletionSource(TaskCreationOptions creationOptions) : base(creationOptions) { }

        public void SetResult() => SetResult(true);

        public bool TrySetResult() => TrySetResult(true);
    }

    internal static class TaskPolyfills
    {
        /// <summary>Waits for the task until the token is cancelled. The task itself keeps running.</summary>
        public static async Task<T> WaitAsync<T>(this Task<T> task, CancellationToken cancellationToken)
        {
            await WaitAsync((Task)task, cancellationToken).ConfigureAwait(false);
            return await task.ConfigureAwait(false);
        }

        /// <summary>Waits for the task until the token is cancelled. The task itself keeps running.</summary>
        public static async Task WaitAsync(this Task task, CancellationToken cancellationToken)
        {
            if (!task.IsCompleted)
            {
                var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                using (cancellationToken.Register(() => cancelled.TrySetResult()))
                {
                    if (await Task.WhenAny(task, cancelled.Task).ConfigureAwait(false) != task)
                        throw new OperationCanceledException(cancellationToken);
                }
            }

            await task.ConfigureAwait(false);
        }

        /// <summary>Waits for the task for at most the given time. The task itself keeps running.</summary>
        public static async Task<T> WaitAsync<T>(this Task<T> task, TimeSpan timeout)
        {
            await WaitAsync((Task)task, timeout).ConfigureAwait(false);
            return await task.ConfigureAwait(false);
        }

        /// <summary>Waits for the task for at most the given time. The task itself keeps running.</summary>
        public static async Task WaitAsync(this Task task, TimeSpan timeout)
        {
            using var delayCancellation = new CancellationTokenSource();
            if (await Task.WhenAny(task, Task.Delay(timeout, delayCancellation.Token)).ConfigureAwait(false) != task)
                throw new TimeoutException();

            delayCancellation.Cancel();
            await task.ConfigureAwait(false);
        }
    }
}
