using System;
using System.Collections.Generic;
using HarmonyLib;
using Newtonsoft.Json;
using UnityEngine;

namespace ToastersRinkCompanion;

public static class UpdatableChat
{
    private const string THINKING_PLACEHOLDER = "{{THINKING}}";
    private const float ANIMATION_INTERVAL = 0.4f;

    // Map message IDs to their chat messages (rows are keyed by ChatMessage reference)
    private static readonly Dictionary<string, ChatMessage> _messages = new Dictionary<string, ChatMessage>();

    // Track messages that are animating: id -> (templateText, lastUpdateTime, dotState)
    private static readonly Dictionary<string, ThinkingState> _thinkingMessages = new Dictionary<string, ThinkingState>();

    private class ThinkingState
    {
        public string TemplateText;
        public float LastUpdateTime;
        public int DotState; // 0-3 for "", ".", "..", "..."
    }

    public static void RegisterHandlers()
    {
        JsonMessageRouter.RegisterHandler("updatable_chat_create", (sender, payloadJson) =>
        {
            if (!MessagingHandler.connectedToToastersRink) return;

            try
            {
                if (string.IsNullOrEmpty(payloadJson))
                {
                    Plugin.LogError("updatable_chat_create: Payload JSON is null or empty");
                    return;
                }

                var payload = JsonConvert.DeserializeObject<UpdatableChatCreatePayload>(payloadJson);
                if (payload == null)
                {
                    Plugin.LogError("updatable_chat_create: Failed to deserialize payload");
                    return;
                }

                CreateUpdatableMessage(payload.id, payload.text);
            }
            catch (Exception e)
            {
                Plugin.LogError($"updatable_chat_create: Failed to parse payload: {e}");
            }
        });

        JsonMessageRouter.RegisterHandler("updatable_chat_update", (sender, payloadJson) =>
        {
            if (!MessagingHandler.connectedToToastersRink) return;

            try
            {
                if (string.IsNullOrEmpty(payloadJson))
                {
                    Plugin.LogError("updatable_chat_update: Payload JSON is null or empty");
                    return;
                }

                var payload = JsonConvert.DeserializeObject<UpdatableChatUpdatePayload>(payloadJson);
                if (payload == null)
                {
                    Plugin.LogError("updatable_chat_update: Failed to deserialize payload");
                    return;
                }

                UpdateMessage(payload.id, payload.text);
            }
            catch (Exception e)
            {
                Plugin.LogError($"updatable_chat_update: Failed to parse payload: {e}");
            }
        });

        JsonMessageRouter.RegisterHandler("updatable_chat_remove", (sender, payloadJson) =>
        {
            if (!MessagingHandler.connectedToToastersRink) return;

            try
            {
                if (string.IsNullOrEmpty(payloadJson))
                {
                    Plugin.LogError("updatable_chat_remove: Payload JSON is null or empty");
                    return;
                }

                var payload = JsonConvert.DeserializeObject<UpdatableChatRemovePayload>(payloadJson);
                if (payload == null)
                {
                    Plugin.LogError("updatable_chat_remove: Failed to deserialize payload");
                    return;
                }

                RemoveMessage(payload.id);
            }
            catch (Exception e)
            {
                Plugin.LogError($"updatable_chat_remove: Failed to parse payload: {e}");
            }
        });

        Plugin.Log("UpdatableChat handlers registered");
    }

    private static void CreateUpdatableMessage(string id, string text)
    {
        // Check if this message has the thinking placeholder
        bool isThinking = text.Contains(THINKING_PLACEHOLDER);
        string displayText = isThinking ? text.Replace(THINKING_PLACEHOLDER, "<color=orange><i>Thinking</i></color>") : text;

        // Add the message (ChatManager plays the notification sound)
        var chatMessage = ChatCompat.AddSystemMessage(displayText);
        if (chatMessage == null)
        {
            Plugin.LogError("UpdatableChat: ChatManager is not available");
            return;
        }

        _messages[id] = chatMessage;
        Plugin.Log($"UpdatableChat: Created message with id '{id}'");

        // Start animation if this is a thinking message
        if (isThinking)
        {
            _thinkingMessages[id] = new ThinkingState
            {
                TemplateText = text,
                LastUpdateTime = Time.time,
                DotState = 0
            };
            Plugin.Log($"UpdatableChat: Started thinking animation for id '{id}'");
        }
    }

    private static void UpdateMessage(string id, string text)
    {
        // Stop any thinking animation for this message
        if (_thinkingMessages.ContainsKey(id))
        {
            _thinkingMessages.Remove(id);
            Plugin.Log($"UpdatableChat: Stopped thinking animation for id '{id}'");
        }

        if (!_messages.TryGetValue(id, out var chatMessage))
        {
            Plugin.Log($"UpdatableChat: No message found with id '{id}' (may have been removed from history)");
            return;
        }

        // Check if the message is still in the chat history
        if (!ChatCompat.IsInHistory(chatMessage))
        {
            Plugin.Log($"UpdatableChat: Message for id '{id}' is no longer in chat, removing from tracking");
            _messages.Remove(id);
            return;
        }

        // Check if the new text also has thinking placeholder (unlikely but handle it)
        if (text.Contains(THINKING_PLACEHOLDER))
        {
            _thinkingMessages[id] = new ThinkingState
            {
                TemplateText = text,
                LastUpdateTime = Time.time,
                DotState = 0
            };
            text = text.Replace(THINKING_PLACEHOLDER, "<color=orange><i>Thinking</i></color>");
        }

        // Fade the chat message back in so the update is visible
        ChatCompat.SetSystemMessageText(chatMessage, text, refocus: true);
    }

    private static void RemoveMessage(string id)
    {
        // Stop any thinking animation
        if (_thinkingMessages.ContainsKey(id))
        {
            _thinkingMessages.Remove(id);
        }

        if (!_messages.TryGetValue(id, out var chatMessage))
        {
            Plugin.Log($"UpdatableChat: No message found with id '{id}' to remove");
            return;
        }

        if (ChatCompat.IsInHistory(chatMessage))
        {
            ChatCompat.RemoveMessage(chatMessage);
            Plugin.Log($"UpdatableChat: Removed message with id '{id}'");
        }

        _messages.Remove(id);
    }

    // Called from UIChat.Update patch to animate thinking messages
    public static void Update()
    {
        if (_thinkingMessages.Count == 0) return;

        float currentTime = Time.time;
        var toRemove = new List<string>();

        foreach (var kvp in _thinkingMessages)
        {
            string id = kvp.Key;
            var state = kvp.Value;

            // Check if enough time has passed for next animation frame
            if (currentTime - state.LastUpdateTime < ANIMATION_INTERVAL) continue;

            // Check if the message still exists
            if (!_messages.TryGetValue(id, out var chatMessage) || !ChatCompat.IsInHistory(chatMessage))
            {
                toRemove.Add(id);
                continue;
            }

            // Advance dot state
            state.DotState = (state.DotState + 1) % 4;
            state.LastUpdateTime = currentTime;

            // Generate dots string
            string dots = state.DotState switch
            {
                0 => "",
                1 => ".",
                2 => "..",
                3 => "...",
                _ => ""
            };

            // Update the message with animated text
            string animatedText = state.TemplateText.Replace(THINKING_PLACEHOLDER, $"<color=orange><i>Thinking{dots}</i></color>");
            ChatCompat.SetSystemMessageText(chatMessage, animatedText, refocus: false);
        }

        // Clean up invalid entries
        foreach (var id in toRemove)
        {
            _thinkingMessages.Remove(id);
            _messages.Remove(id);
        }
    }

    // Call this on disconnect to clean up
    public static void Clear()
    {
        _messages.Clear();
        _thinkingMessages.Clear();
        Plugin.Log("UpdatableChat: Cleared all tracked messages");
    }

    // Patch UIManager.Update to drive our animations (UIChat no longer has Update in b312)
    [HarmonyPatch(typeof(UIManager), "Update")]
    public class UIChatUpdatePatch
    {
        [HarmonyPostfix]
        public static void Postfix()
        {
            Update();
            ToastersRinkCompanion.modifiers.VotePopupUI.Tick();
        }
    }

    [Serializable]
    public class UpdatableChatCreatePayload
    {
        public string id;
        public string text;
    }

    [Serializable]
    public class UpdatableChatUpdatePayload
    {
        public string id;
        public string text;
    }

    [Serializable]
    public class UpdatableChatRemovePayload
    {
        public string id;
    }
}
