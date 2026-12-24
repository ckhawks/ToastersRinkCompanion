using System;
using Newtonsoft.Json;

namespace ToastersRinkCompanion.modifiers;

/// <summary>
/// Admin polls from the server (/poll). Shown in <see cref="VotePopupUI"/>; a pick goes back as
/// poll_pick. The server never runs a poll and a modifier vote at once.
/// </summary>
public static class PollMessaging
{
    /// <summary>The running poll, or the one whose result is still on screen. Null otherwise.</summary>
    public static PollState CurrentPoll;

    public static bool IsLive => CurrentPoll != null && !CurrentPoll.Ended;

    public static void RegisterHandlers()
    {
        JsonMessageRouter.RegisterHandler("poll_state", (sender, payloadJson) =>
        {
            if (!MessagingHandler.connectedToToastersRink) return;
            try
            {
                var payload = JsonConvert.DeserializeObject<PollStatePayload>(payloadJson);
                if (payload?.options == null) return;

                bool isNew = CurrentPoll == null
                    || CurrentPoll.Ended
                    || CurrentPoll.Question != payload.question
                    || CurrentPoll.Options.Length != payload.options.Length;

                if (isNew) CurrentPoll = new PollState();

                CurrentPoll.Question = payload.question;
                CurrentPoll.Options = payload.options;
                CurrentPoll.Counts = payload.counts ?? new int[payload.options.Length];
                CurrentPoll.MyPick = payload.myPick;
                CurrentPoll.InitiatorName = payload.initiatorName;
                CurrentPoll.TotalSeconds = (float)payload.totalSeconds;
                CurrentPoll.SecondsRemaining = (float)payload.secondsRemaining;

                if (isNew) VotePopupUI.ShowPoll();
                else VotePopupUI.UpdatePoll();
            }
            catch (Exception e)
            {
                Plugin.LogError($"Failed to parse poll_state: {e}");
            }
        });

        JsonMessageRouter.RegisterHandler("poll_ended", (sender, payloadJson) =>
        {
            if (!MessagingHandler.connectedToToastersRink) return;
            try
            {
                var payload = JsonConvert.DeserializeObject<PollEndedPayload>(payloadJson);
                if (payload == null || CurrentPoll == null) return;

                CurrentPoll.Ended = true;
                if (payload.counts != null && payload.counts.Length == CurrentPoll.Options.Length)
                    CurrentPoll.Counts = payload.counts;
                CurrentPoll.Winners = payload.winners ?? Array.Empty<int>();

                VotePopupUI.ShowPollResult();
            }
            catch (Exception e)
            {
                Plugin.LogError($"Failed to parse poll_ended: {e}");
            }
        });
    }

    /// <summary>Picks an option (0-based) in the running poll.</summary>
    public static void SendPick(int index)
    {
        if (!IsLive || index < 0 || index >= CurrentPoll.Options.Length) return;
        JsonMessageRouter.SendMessage("poll_pick", 0, new PollPickPayload { index = index });
    }

    public static void Teardown()
    {
        CurrentPoll = null;
    }

    public class PollState
    {
        public string Question;
        public string[] Options;
        public int[] Counts;
        public int MyPick = -1;
        public string InitiatorName;
        public float TotalSeconds;
        public float SecondsRemaining;
        public bool Ended;
        public int[] Winners = Array.Empty<int>();
    }

    [Serializable]
    public class PollStatePayload
    {
        public string question;
        public string[] options;
        public int[] counts;
        public int myPick;
        public string initiatorName;
        public double secondsRemaining;
        public double totalSeconds;
    }

    [Serializable]
    public class PollEndedPayload
    {
        public int[] counts;
        public int[] winners;
        public bool endedEarly;
    }

    [Serializable]
    public class PollPickPayload
    {
        public int index;
    }
}
