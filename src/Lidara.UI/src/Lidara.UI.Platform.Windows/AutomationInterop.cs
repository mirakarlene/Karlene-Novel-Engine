// SPDX-FileCopyrightText: 2026 Творческая группа Lidara InDev
// SPDX-License-Identifier: MIT

using System.Runtime.InteropServices;

namespace Lidara.UI.Platform.Windows;

// UIAutomationCore.h defines independent IUnknown interfaces, even for
// fragments and roots. Keep each vtable in SDK order. In particular, UIA
// expects BOOL (four bytes), VARIANT properties and UTF-16 input strings.
[ComImport, Guid("d6dd68d1-86fd-4332-8666-9abedea2d24c"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IRawElementProviderSimple
{
    int ProviderOptions { get; }
    [return: MarshalAs(UnmanagedType.IUnknown)] object? GetPatternProvider(int patternId);
    [return: MarshalAs(UnmanagedType.Struct)] object? GetPropertyValue(int propertyId);
    IRawElementProviderSimple? HostRawElementProvider { get; }
}

internal enum NavigateDirection { Parent, NextSibling, PreviousSibling, FirstChild, LastChild }
internal enum ToggleState { Off, On, Indeterminate }
internal enum ScrollAmount { LargeDecrement, SmallDecrement, NoAmount, LargeIncrement, SmallIncrement }

[StructLayout(LayoutKind.Sequential)]
internal readonly record struct Rect(double Left, double Top, double Width, double Height)
{
    internal static Rect Empty => default;
    internal bool IsEmpty => Width <= 0 || Height <= 0;
    internal double Right => Left + Width;
    internal double Bottom => Top + Height;
}

[ComImport, Guid("f7063da8-8359-439c-9297-bbc5299a7d87"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IRawElementProviderFragment
{
    IRawElementProviderFragment? Navigate(NavigateDirection direction);
    [return: MarshalAs(UnmanagedType.SafeArray, SafeArraySubType = VarEnum.VT_I4)] int[]? GetRuntimeId();
    Rect BoundingRectangle { get; }
    [return: MarshalAs(UnmanagedType.SafeArray, SafeArraySubType = VarEnum.VT_UNKNOWN)]
    IRawElementProviderSimple[]? GetEmbeddedFragmentRoots();
    void SetFocus();
    IRawElementProviderFragmentRoot FragmentRoot { get; }
}

[ComImport, Guid("620ce2a5-ab8f-40a9-86cb-de3c75599b58"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IRawElementProviderFragmentRoot
{
    IRawElementProviderFragment? ElementProviderFromPoint(double x, double y);
    IRawElementProviderFragment? GetFocus();
}

[ComImport, Guid("54fcb24b-e18e-47a2-b4d3-eccbe77599a2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IInvokeProvider { void Invoke(); }

[ComImport, Guid("c7935180-6fb3-4201-b174-7df73adbf64a"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IValueProvider
{
    void SetValue([MarshalAs(UnmanagedType.LPWStr)] string value);
    string Value { [return: MarshalAs(UnmanagedType.BStr)] get; }
    bool IsReadOnly { [return: MarshalAs(UnmanagedType.Bool)] get; }
}

[ComImport, Guid("56d00bd0-c4f4-433c-a836-1a52a57e0892"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IToggleProvider
{
    void Toggle();
    ToggleState ToggleState { get; }
}

[ComImport, Guid("36dc7aef-33e6-4691-afe1-2be7274b3d33"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IRangeValueProvider
{
    void SetValue(double value);
    double Value { get; }
    bool IsReadOnly { [return: MarshalAs(UnmanagedType.Bool)] get; }
    double Maximum { get; }
    double Minimum { get; }
    double LargeChange { get; }
    double SmallChange { get; }
}

[ComImport, Guid("fb8b03af-3bdf-48d4-bd36-1a65793be168"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ISelectionProvider
{
    [return: MarshalAs(UnmanagedType.SafeArray, SafeArraySubType = VarEnum.VT_UNKNOWN)]
    IRawElementProviderSimple[] GetSelection();
    bool CanSelectMultiple { [return: MarshalAs(UnmanagedType.Bool)] get; }
    bool IsSelectionRequired { [return: MarshalAs(UnmanagedType.Bool)] get; }
}

[ComImport, Guid("2acad808-b2d4-452d-a407-91ff1ad167b2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ISelectionItemProvider
{
    void Select();
    void AddToSelection();
    void RemoveFromSelection();
    bool IsSelected { [return: MarshalAs(UnmanagedType.Bool)] get; }
    IRawElementProviderSimple SelectionContainer { get; }
}

[ComImport, Guid("b38b8077-1fc3-42a5-8cae-d40c2215055a"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IScrollProvider
{
    void Scroll(ScrollAmount horizontalAmount, ScrollAmount verticalAmount);
    void SetScrollPercent(double horizontalPercent, double verticalPercent);
    double HorizontalScrollPercent { get; }
    double VerticalScrollPercent { get; }
    double HorizontalViewSize { get; }
    double VerticalViewSize { get; }
    bool HorizontallyScrollable { [return: MarshalAs(UnmanagedType.Bool)] get; }
    bool VerticallyScrollable { [return: MarshalAs(UnmanagedType.Bool)] get; }
}

// UIAutomationClient.h identifiers used by the provider. No UIA client
// or managed WindowsDesktop runtime is required in the target application.
internal static class Uia
{
    internal const int InvokePattern = 10000, SelectionPattern = 10001, ValuePattern = 10002,
        RangeValuePattern = 10003, ScrollPattern = 10004, SelectionItemPattern = 10010, TogglePattern = 10015;
    internal const int FocusChanged = 20005, ElementSelected = 20012, LiveRegionChanged = 20024;
    internal const int ControlType = 30003, Name = 30005, HasKeyboardFocus = 30008,
        IsKeyboardFocusable = 30009, IsEnabled = 30010, AutomationId = 30011,
        IsControlElement = 30016, IsContentElement = 30017, IsPassword = 30019,
        IsOffscreen = 30022, Value = 30045, ToggleState = 30086, LiveSetting = 30135;
    internal const int Button = 50000, CheckBox = 50002, ComboBox = 50003, Edit = 50004, Hyperlink = 50005, Image = 50006,
        ListItem = 50007, List = 50008, ProgressBar = 50012, RadioButton = 50013, StatusBar = 50017,
        Text = 50020, Group = 50026, Pane = 50033;
    internal const int ServerSideProvider = 2, AppendRuntimeId = 3, Polite = 1;

    private const string Library = "UIAutomationCore.dll";
    [DllImport(Library)] internal static extern nint UiaReturnRawElementProvider(nint hwnd, nint w, nint l, IRawElementProviderSimple provider);
    [DllImport(Library, PreserveSig = false)] internal static extern IRawElementProviderSimple UiaHostProviderFromHwnd(nint hwnd);
    [DllImport(Library)] internal static extern int UiaClientsAreListening();
    [DllImport(Library)] internal static extern int UiaRaiseAutomationEvent(IRawElementProviderSimple provider, int eventId);
    [DllImport(Library)] internal static extern int UiaRaiseStructureChangedEvent(IRawElementProviderSimple provider, int change, int[] id, int length);
    [DllImport(Library)] internal static extern int UiaRaiseAutomationPropertyChangedEvent(IRawElementProviderSimple provider,
        int property, [MarshalAs(UnmanagedType.Struct)] object before, [MarshalAs(UnmanagedType.Struct)] object after);
}
