using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;

namespace Hush.Windows;

internal readonly record struct InsertionTarget(FocusSnapshot Focus, Task<int[]?>? FieldId)
{
    public bool IsValid => Focus.Window != 0 && FieldId is not null;
}

internal static class TextInsertion
{
    // A hung accessibility provider must never block capture or accumulate worker threads.
    private static readonly SemaphoreSlim ProbeSlot = new(1, 1);
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromMilliseconds(1200);

    public static InsertionTarget CaptureTarget()
    {
        var focus = FocusSnapshot.Current();
        return focus == default ? default : new InsertionTarget(focus, InspectFieldAsync());
    }

    public static async Task<bool> InsertAsync(InsertionTarget target, string text)
    {
        if (!target.IsValid || !CanType(text) || target.Focus != FocusSnapshot.Current())
            return false;

        var original = await target.FieldId!;
        if (original is null)
            return false;

        // Releasing Space ends the recording even if Ctrl or Alt is still down.
        long deadline = Environment.TickCount64 + 1200;
        while (KeyboardState.ModifiersDown())
        {
            if (Environment.TickCount64 >= deadline || target.Focus != FocusSnapshot.Current())
                return false;
            await Task.Delay(25);
        }

        // Browser tabs and multiple editable elements can share a single native HWND.
        var current = await InspectFieldAsync();
        if (current is null || !original.AsSpan().SequenceEqual(current))
            return false;

        var inputs = new Input[text.Length * 2];
        for (int i = 0; i < text.Length; i++)
        {
            inputs[2 * i] = new Input(text[i], keyUp: false);
            inputs[2 * i + 1] = new Input(text[i], keyUp: true);
        }

        // Keep the last focus check beside the single, non-interleaved Unicode batch.
        if (KeyboardState.ModifiersDown() || target.Focus != FocusSnapshot.Current())
            return false;
        return SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>()) == inputs.Length;
    }

    internal static bool CanType(string text)
    {
        // Leave oversized and multiline transcripts intact for manual copy. Never synthesize
        // a submit, navigation key or other control character on behalf of a speech model.
        const int MaxCodeUnits = 8192;
        if (string.IsNullOrWhiteSpace(text) || text.Length > MaxCodeUnits)
            return false;
        for (int i = 0; i < text.Length; i++)
        {
            if (char.IsControl(text[i]) || text[i] is '\u2028' or '\u2029')
                return false;
            if (char.IsSurrogate(text[i]))
            {
                if (!char.IsSurrogatePair(text, i))
                    return false;
                i++;
            }
        }
        return true;
    }

    private static async Task<int[]?> InspectFieldAsync()
    {
        if (!ProbeSlot.Wait(0))
            return null;
        try
        {
            return await Task.Run(ReadEditableFieldId).WaitAsync(ProbeTimeout).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            return null;
        }
    }

    private static int[]? ReadEditableFieldId()
    {
        try
        {
            var field = AutomationElement.FocusedElement;
            if (field is null || field.Current.IsPassword || !field.Current.IsEnabled)
                return null;
            var type = field.Current.ControlType;
            if (type != ControlType.Edit && type != ControlType.Document)
                return null;

            if (field.TryGetCurrentPattern(ValuePattern.Pattern, out var value))
            {
                if (((ValuePattern)value).Current.IsReadOnly)
                    return null;
            }
            else if (type == ControlType.Document)
            {
                // Browsers also expose normal web pages as documents.
                if (!field.TryGetCurrentPattern(TextPattern.Pattern, out var pattern))
                    return null;
                var selection = ((TextPattern)pattern).GetSelection();
                if (selection.Length != 1 ||
                    selection[0].GetAttributeValue(TextPattern.IsReadOnlyAttribute) is not false)
                    return null;
            }

            var id = field.GetRuntimeId();
            return id is { Length: > 0 } ? id : null;
        }
        catch (Exception ex) when (ex is ElementNotAvailableException or ElementNotEnabledException
            or COMException or Win32Exception or InvalidOperationException or NotSupportedException
            or UnauthorizedAccessException or ArgumentException)
        {
            // Inaccessible, unsupported or disappearing controls require explicit copy.
            return null;
        }
        finally
        {
            ProbeSlot.Release();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        private readonly uint _type;
        private readonly KeyboardInput _keyboard;
        // INPUT's native union also holds MOUSEINPUT, eight bytes larger on x86 and x64.
        private uint _padding1, _padding2;

        public Input(char character, bool keyUp)
        {
            const uint InputKeyboard = 1, Unicode = 4, KeyUp = 2;
            _type = InputKeyboard;
            _keyboard = new KeyboardInput { Scan = character, Flags = keyUp ? Unicode | KeyUp : Unicode };
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort VirtualKey, Scan;
        public uint Flags, Time;
        public nuint ExtraInfo;
    }

    [DllImport("user32.dll")]
    private static extern uint SendInput(uint count, [In] Input[] inputs, int inputSize);
}
