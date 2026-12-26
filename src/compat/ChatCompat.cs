using System.Reflection;
using HarmonyLib;
using UnityEngine.UIElements;

namespace ToastersRinkCompanion.compat;

/// b1494 chat plumbing.
/// - ChatManager.Client_SendChatMessage is private; sending goes through ChatMessageSendRequested.
/// - UIChat no longer has AddChatMessage / uiChatMessages. Messages live in ChatRegistry and the
///   view reconciles one UIChatMessage row per ChatMessage (by reference) in its private
///   KeyedElementList chatMessageRows. A row only exists once the chat view has rendered.
public static class ChatCompat
{
    private static readonly FieldInfo ChatMessageRowsField = AccessTools.Field(typeof(UIChat), "chatMessageRows");
    private static readonly MethodInfo StartExpiryTweenMethod = AccessTools.Method(typeof(UIChatMessage), "StartExpiryTween");

    public static UIChat Chat => UiViews.Get<UIChat>();

    public static bool IsChatFocused
    {
        get
        {
            var chat = Chat;
            return chat != null && chat.IsFocused;
        }
    }

    /// Whether key presses belong to something other than play: chat, a menu, or another mod's text
    /// box (PuckPhone sets this flag while you type). Every shortcut has to check it, because an
    /// InputAction still fires while the game ignores its own binds.
    public static bool KeysTaken => IsChatFocused || GlobalStateManager.UIState.IsGameInputBlocked;

    /// Sends a chat line (or /command) to the server as if typed by the local player.
    public static void Send(string content, bool isTeamChat = false)
    {
        EventManager.Trigger(new ChatMessageSendRequested(content, isTeamChat));
    }

    /// Adds a local system line. ChatManager raises ChatMessageAdded, which also plays the
    /// notification sound. Returns the message so callers can edit or remove it later.
    public static ChatMessage AddSystemMessage(string content)
    {
        var chatManager = GameSingleton<ChatManager>.Instance;
        if (chatManager == null) return null;
        var chatMessage = ChatMessage.CreateSystem(content);
        chatManager.AddChatMessage(chatMessage);
        return chatMessage;
    }

    public static void RemoveMessage(ChatMessage chatMessage)
    {
        if (chatMessage == null) return;
        GameSingleton<ChatManager>.Instance?.RemoveChatMessage(chatMessage);
    }

    public static bool IsInHistory(ChatMessage chatMessage)
    {
        if (chatMessage == null) return false;
        var messages = ChatRegistry.ChatMessages;
        for (int i = 0; i < messages.Count; i++)
            if (ReferenceEquals(messages[i], chatMessage)) return true;
        return false;
    }

    public static bool TryGetRow(ChatMessage chatMessage, out UIChatMessage row)
    {
        row = null;
        var chat = Chat;
        if (chat == null || chatMessage == null || ChatMessageRowsField == null) return false;
        var rows = ChatMessageRowsField.GetValue(chat) as KeyedElementList<ChatMessage, UIChatMessage>;
        return rows != null && rows.TryGet(chatMessage, out row);
    }

    public static Label GetRowLabel(UIChatMessage row)
    {
        return row?.VisualElement?.Q<Label>();
    }

    /// Replaces the text of a system message in place. The ChatMessage content is updated
    /// so a row created later (chat hidden, UI reload) shows the new text, and an existing
    /// row is repainted immediately. With refocus, the message is un-faded and its expiry
    /// timer restarts.
    public static void SetSystemMessageText(ChatMessage chatMessage, string text, bool refocus)
    {
        if (chatMessage == null) return;
        if (refocus) chatMessage.Timestamp = TimeUtils.GetTimestamp();
        try { chatMessage.Content = text; }
        catch { /* longer than FixedString512Bytes; the live row below still gets the full text */ }

        if (!TryGetRow(chatMessage, out var row)) return;
        row.Content = text;
        var label = GetRowLabel(row);
        if (label != null)
        {
            string resolved = PlayerUtils.ResolvePlayerTags(text);
            label.text = resolved;
            label.style.display = resolved.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
        }

        if (refocus)
        {
            row.Focus();
            StartExpiryTweenMethod?.Invoke(row, null);
        }
    }
}
