using System;
using HollowConnect;

internal static class BossTravelTests {
    private static void Check(bool value, string message = "BossTravel invariant failed") {
        if (!value) throw new Exception(message);
    }

    internal static void Register(Action<string, Action> test) {
        test("Pantheon door launch in Godhome hub does not reset the newly started sequence", () => {
            foreach (var hub in new[] { "GG_Atrium", "GG_Atrium_Roof", "GG_Workshop" }) {
                // Same hub scene handle AND pending SetupEvent during the ~2s Pantheon door cutscene.
                Check(!BossTravel.ShouldResetStaleHubSequence(
                    scene: hub, matches: false, inSceneTransition: false,
                    hasPendingSetupEvent: true, activeSceneHandle: 42, startSceneHandle: 42),
                    hub + " same handle + pending setup must not reset");
                // Same hub scene handle alone protects a launch in the current hub instance.
                Check(!BossTravel.ShouldResetStaleHubSequence(
                    scene: hub, matches: false, inSceneTransition: false,
                    hasPendingSetupEvent: false, activeSceneHandle: 42, startSceneHandle: 42),
                    hub + " same handle must not reset");
                // Pending SetupEvent alone protects a sequence started before Register or across handles.
                Check(!BossTravel.ShouldResetStaleHubSequence(
                    scene: hub, matches: false, inSceneTransition: false,
                    hasPendingSetupEvent: true, activeSceneHandle: 42, startSceneHandle: int.MinValue),
                    hub + " pending setup must not reset");
                Check(!BossTravel.ShouldResetStaleHubSequence(
                    scene: hub, matches: false, inSceneTransition: false,
                    hasPendingSetupEvent: true, activeSceneHandle: 99, startSceneHandle: 42),
                    hub + " pending setup with different handle must not reset");
            }
        });

        test("genuine stale Pantheon sequence in a reloaded Godhome hub resets cleanly", () => {
            foreach (var hub in new[] { "GG_Atrium", "GG_Atrium_Roof", "GG_Workshop" }) {
                Check(BossTravel.ShouldResetStaleHubSequence(
                    scene: hub, matches: false, inSceneTransition: false,
                    hasPendingSetupEvent: false, activeSceneHandle: 99, startSceneHandle: 42),
                    hub + " reloaded hub with stale sequence must reset");
                Check(BossTravel.ShouldResetStaleHubSequence(
                    scene: hub, matches: false, inSceneTransition: false,
                    hasPendingSetupEvent: false, activeSceneHandle: 99, startSceneHandle: int.MinValue),
                    hub + " reloaded hub with unknown start handle must reset");
            }
        });

        test("non-hub rooms, active transitions, and matching scenes never trigger stale hub reset", () => {
            Check(!BossTravel.ShouldResetStaleHubSequence(
                scene: "GG_Vengefly_V", matches: false, inSceneTransition: false,
                hasPendingSetupEvent: false, activeSceneHandle: 99, startSceneHandle: 42),
                "boss room must not trigger hub reset");
            Check(!BossTravel.ShouldResetStaleHubSequence(
                scene: "GG_Spa", matches: false, inSceneTransition: false,
                hasPendingSetupEvent: false, activeSceneHandle: 99, startSceneHandle: 42),
                "Pantheon rest room must not trigger hub reset");
            Check(!BossTravel.ShouldResetStaleHubSequence(
                scene: "Town", matches: false, inSceneTransition: false,
                hasPendingSetupEvent: false, activeSceneHandle: 99, startSceneHandle: 42),
                "non-Godhome room must not trigger hub reset");
            Check(!BossTravel.ShouldResetStaleHubSequence(
                scene: "GG_Atrium_Roof", matches: false, inSceneTransition: true,
                hasPendingSetupEvent: false, activeSceneHandle: 99, startSceneHandle: 42),
                "active scene transition must not trigger hub reset");
            Check(!BossTravel.ShouldResetStaleHubSequence(
                scene: "GG_Atrium_Roof", matches: true, inSceneTransition: false,
                hasPendingSetupEvent: false, activeSceneHandle: 99, startSceneHandle: 42),
                "matching scene must not trigger hub reset");
        });
    }
}
