using System;
using System.Collections;
using System.Text.RegularExpressions;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Global.Publisher.CrazyGames.Tests
{
    // The start waits for the init of the SDK at most the timeout: an SDK that answers in time is up, one that never
    // answers (its script blocked) or answers late is down for the session, and the late answer changes nothing.
    public class CrazyGamesStartTests
    {
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(0.3);

        [UnityTest]
        public IEnumerator InitInTime_IsUp() => UniTask.ToCoroutine(async () =>
        {
            var sdk = new FakeCrazyGamesSdk();
            sdk.CompleteInit();

            Assert.IsTrue(await CrazyGamesStart.Init(sdk, Timeout));
        });

        [UnityTest]
        public IEnumerator InitWithinTheTimeout_IsUp() => UniTask.ToCoroutine(async () =>
        {
            var sdk = new FakeCrazyGamesSdk();
            var start = CrazyGamesStart.Init(sdk, Timeout);

            await UniTask.Delay(TimeSpan.FromSeconds(0.05), DelayType.Realtime);
            sdk.CompleteInit();

            Assert.IsTrue(await start);
        });

        [UnityTest]
        public IEnumerator NeverInits_IsDownAfterTheTimeout() => UniTask.ToCoroutine(async () =>
        {
            var sdk = new FakeCrazyGamesSdk();
            var startedAt = DateTime.UtcNow;

            var isUp = await CrazyGamesStart.Init(sdk, Timeout);

            Assert.IsFalse(isUp);
            LogAssert.Expect(LogType.Warning, new Regex("did not initialise"));
            Assert.GreaterOrEqual(DateTime.UtcNow - startedAt, Timeout - TimeSpan.FromMilliseconds(50));
        });

        [UnityTest]
        public IEnumerator InitsLate_StaysDown() => UniTask.ToCoroutine(async () =>
        {
            var sdk = new FakeCrazyGamesSdk();

            var isUp = await CrazyGamesStart.Init(sdk, Timeout);
            sdk.CompleteInit();
            await UniTask.Yield();

            Assert.IsFalse(isUp);
        });
    }
}
