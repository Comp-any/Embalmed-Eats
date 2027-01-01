using System;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace EmbalmedEats.Tests;

/// <summary>For the Lua tests: a command typed as the server's console types it, and what it answered. class("EmbalmedEats.Tests.Said").To(c.Sapi, "/embalmedeats help")</summary>
public sealed class Said
{
    public bool Done { get; private set; }
    public bool Failed { get; private set; }
    public string Text { get; private set; } = "";

    public static Said To(ICoreServerAPI sapi, string command)
    {
        var said = new Said();
        var args = new TextCommandCallingArgs
        {
            Caller = new Caller { Type = EnumCallerType.Console, CallerRole = "admin", CallerPrivileges = new[] { "*" }, FromChatGroupId = Vintagestory.API.Config.GlobalConstants.ConsoleGroup },
            LanguageCode = "en"
        };
        sapi.ChatCommands.ExecuteUnparsed(command, args, r =>
        {
            if (r.Status == EnumCommandStatus.Deferred) return;
            said.Text = r.StatusMessage ?? "";
            said.Failed = r.Status != EnumCommandStatus.Success;
            said.Done = true;
        });
        return said;
    }

    /// <summary>The first part of the text that looks like a text key that has no text.</summary>
    public string? Missing => Text.Split('\n').FirstOrDefault(l => l.Contains("embalmedeats:doctor-", StringComparison.Ordinal) || l.Contains("embalmedeats:help", StringComparison.Ordinal));
}
