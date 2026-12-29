using System;
using System.Collections;
using Cysharp.Threading.Tasks;
using Global.Web;
using NUnit.Framework;
using UnityEngine.TestTools;

namespace Internal.Tests;

public class WebLoadingScreenTests
{
    [UnityTest]
    public IEnumerator Timeout_StopsPollingThePage() => UniTask.ToCoroutine(async () =>
    {
        var calls = 0;
        var ready = false;

        try
        {
            await WebLoadingScreen.WaitForShow(IsShown, TimeSpan.FromMilliseconds(10));
            Assert.Fail("A hidden page should time out");
        }
        catch (TimeoutException)
        {
            var atTimeout = calls;
            ready = true;
            // The editor pumps UniTask without advancing the player's frame counter.
            await UniTask.Yield();
            await UniTask.Yield();
            Assert.AreEqual(atTimeout, calls);
        }

        bool IsShown()
        {
            calls++;
            return ready;
        }
    });
}
