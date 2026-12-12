using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using System.Windows.Automation.Text;

internal static class UiQuery
{
    const int MaxCharacters = 12000;

    static int Main(string[] args)
    {
        try
        {
            if (args.Length == 2 && args[0] == "dialog")
            {
                string bounds = Dialog(new IntPtr(long.Parse(args[1])));
                if (bounds != null) Console.WriteLine(bounds);
                return 0;
            }
            if (args.Length == 2 && args[0] == "text")
            {
                string text = FocusedText(int.Parse(args[1]));
                if (text != null) Console.Write(text);
                return 0;
            }
            if (args.Length == 2 && args[0] == "send")
            {
                Console.Write(SendReady(new IntPtr(long.Parse(args[1]))) ? "1" : "0");
                return 0;
            }
        }
        catch (ElementNotAvailableException) { }
        catch (InvalidOperationException) { }
        catch (UnauthorizedAccessException) { }
        catch (System.Runtime.InteropServices.COMException) { }
        catch (FormatException) { }
        catch (OverflowException) { }
        return 1;
    }

    static string Dialog(IntPtr window)
    {
        if (window == IntPtr.Zero) return null;
        var root = AutomationElement.FromHandle(window);
        var focused = AutomationElement.FocusedElement;
        string candidate = null;
        for (int i = 0; focused != null && i < 32; i++)
        {
            if (Automation.Compare(focused, root)) break;
            if (candidate == null && IsDialog(focused)) candidate = Box(focused);
            focused = TreeWalker.RawViewWalker.GetParent(focused);
        }
        if (focused != null && Automation.Compare(focused, root) && candidate != null) return candidate;
        var dialog = root.FindFirst(TreeScope.Descendants, new AndCondition(
            new PropertyCondition(AutomationElement.IsDialogProperty, true),
            new PropertyCondition(AutomationElement.IsOffscreenProperty, false)));
        return dialog == null ? null : Box(dialog);
    }

    static bool IsDialog(AutomationElement element)
    {
        if (Equals(element.GetCurrentPropertyValue(AutomationElement.IsDialogProperty, true), true))
            return true;
        string type = element.Current.LocalizedControlType;
        return string.Equals(type, "dialog", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(type, "alert dialog", StringComparison.OrdinalIgnoreCase) ||
            (type ?? "").StartsWith("диалог", StringComparison.OrdinalIgnoreCase);
    }

    static string Box(AutomationElement element)
    {
        var bounds = element.Current.BoundingRectangle;
        if (element.Current.IsOffscreen || bounds.IsEmpty || bounds.Width < 40 || bounds.Height < 40)
            return null;
        return ((int)Math.Floor(bounds.Left)).ToString() + "," + ((int)Math.Floor(bounds.Top)).ToString() + "," +
            ((int)Math.Ceiling(bounds.Right)).ToString() + "," + ((int)Math.Ceiling(bounds.Bottom)).ToString();
    }

    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr hwnd, out int process);

    static string FocusedText(int sourceProcess)
    {
        var element = AutomationElement.FocusedElement;
        object pattern;
        for (int level = 0; level < 16 && element != null; level++)
        {
            if (element.Current.IsPassword) return null;
            if (element.Current.ProcessId != sourceProcess) break;
            if (element.TryGetCurrentPattern(TextPattern.Pattern, out pattern))
            {
                string text = ReadPattern((TextPattern)pattern);
                if (text != null) return text;
            }
            element = TreeWalker.RawViewWalker.GetParent(element);
        }
        int foregroundProcess;
        IntPtr active = GetForegroundWindow();
        GetWindowThreadProcessId(active, out foregroundProcess);
        if (foregroundProcess != sourceProcess || active == IntPtr.Zero) return null;
        var root = AutomationElement.FromHandle(active);
        var documents = root.FindAll(TreeScope.Descendants, new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document),
            new PropertyCondition(AutomationElement.IsTextPatternAvailableProperty, true),
            new PropertyCondition(AutomationElement.IsOffscreenProperty, false)));
        foreach (AutomationElement document in documents)
        {
            if (document.Current.ProcessId != sourceProcess || document.Current.IsPassword ||
                !document.TryGetCurrentPattern(TextPattern.Pattern, out pattern)) continue;
            string text = ReadPattern((TextPattern)pattern);
            if (text != null) return text;
        }
        return null;
    }

    static string ReadPattern(TextPattern pattern)
    {
        var parts = new List<string>();
        int remaining = MaxCharacters;
        foreach (var range in pattern.GetSelection())
        {
            if (range.CompareEndpoints(TextPatternRangeEndpoint.Start, range, TextPatternRangeEndpoint.End) == 0)
                continue;
            string selected = range.GetText(remaining).Trim();
            if (selected.Length == 0) continue;
            parts.Add(selected);
            remaining -= selected.Length + Environment.NewLine.Length;
            if (remaining <= 0) break;
        }
        if (parts.Count != 0) return string.Join(Environment.NewLine, parts);
        return null;
    }

    static bool SendReady(IntPtr destination)
    {
        var window = AutomationElement.FromHandle(destination);
        var sendButton = new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
            new PropertyCondition(AutomationElement.IsEnabledProperty, true),
            new PropertyCondition(AutomationElement.IsOffscreenProperty, false),
            new OrCondition(new[] { "Send", "Send message", "Отправить", "Отправить сообщение" }
                .Select(name => (Condition)new PropertyCondition(AutomationElement.NameProperty, name,
                    PropertyConditionFlags.IgnoreCase)).ToArray()));
        return window.FindFirst(TreeScope.Descendants, sendButton) != null;
    }
}
