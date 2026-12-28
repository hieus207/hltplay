// ContractsHelp.cs : help for a PC whose DirectDraw does not open the game, or that brings it up very slowly. Every step is a question first.
using System;

namespace DeCheLan
{
    public sealed class HelpAsk { public string Key, Title, Text, Yes, No; }

    /// <summary>cnc-ddraw of its author, fetched only after the player said yes.</summary>
    public interface IDdrawFile
    {
        string Problem();                               // null = there and exactly the checked file
        string Install(Action<int> percent);            // waits; null = OK, else reason
        void Remove();
    }

    public interface IAppHelp
    {
        void AnswerHelp(string key, bool yes);          // AppState.HelpAsk
        void RemoveDdraw();
    }
}
