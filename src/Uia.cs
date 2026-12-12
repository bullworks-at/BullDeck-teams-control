using System.Runtime.InteropServices;

namespace TeamsControl;

// Minimale COM-Anbindung an UI Automation (UIAutomationCore.dll, Teil von Windows).
// Nur die benötigten Methoden sind ausformuliert; die übrigen Einträge halten die
// Reihenfolge der Methodentabelle aus UIAutomationClient.h ein und werden nie aufgerufen.

[ComImport, Guid("ff48dba4-60ef-4201-aa87-54103eef594e")]
class CUIAutomation { }

[StructLayout(LayoutKind.Sequential)]
public struct UiaRect { public int Left, Top, Right, Bottom; }

[ComImport, Guid("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IUIAutomation
{
    void _CompareElements();
    void _CompareRuntimeIds();
    void _GetRootElement();
    IUIAutomationElement ElementFromHandle(IntPtr hwnd);
    void _ElementFromPoint();
    IUIAutomationElement GetFocusedElement();
    void _GetRootElementBuildCache();
    void _ElementFromHandleBuildCache();
    void _ElementFromPointBuildCache();
    void _GetFocusedElementBuildCache();
    void _CreateTreeWalker();
    void _get_ControlViewWalker();
    void _get_ContentViewWalker();
    void _get_RawViewWalker();
    void _get_RawViewCondition();
    void _get_ControlViewCondition();
    void _get_ContentViewCondition();
    void _CreateCacheRequest();
    IUIAutomationCondition CreateTrueCondition();
    void _CreateFalseCondition();
    IUIAutomationCondition CreatePropertyCondition(int propertyId, [MarshalAs(UnmanagedType.Struct)] object value);
}

[ComImport, Guid("352ffba8-0973-437c-a61f-f64cafd81df9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IUIAutomationCondition { }

[ComImport, Guid("d22108aa-8ac5-49a5-837b-37bbb3d7591e"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IUIAutomationElement
{
    void _SetFocus();
    void _GetRuntimeId();
    [return: MarshalAs(UnmanagedType.Interface)]
    IUIAutomationElement? FindFirst(int scope, IUIAutomationCondition condition);
    [return: MarshalAs(UnmanagedType.Interface)]
    IUIAutomationElementArray? FindAll(int scope, IUIAutomationCondition condition);
    void _FindFirstBuildCache();
    void _FindAllBuildCache();
    void _BuildUpdatedCache();
    void _GetCurrentPropertyValue();
    void _GetCurrentPropertyValueEx();
    void _GetCachedPropertyValue();
    void _GetCachedPropertyValueEx();
    IntPtr GetCurrentPatternAs(int patternId, ref Guid riid);
    void _GetCachedPatternAs();
    void _GetCurrentPattern();
    void _GetCachedPattern();
    void _GetCachedParent();
    void _GetCachedChildren();
    void _get_CurrentProcessId();
    int CurrentControlType { get; }
    void _get_CurrentLocalizedControlType();
    string CurrentName { [return: MarshalAs(UnmanagedType.BStr)] get; }
    void _get_CurrentAcceleratorKey();
    void _get_CurrentAccessKey();
    void _get_CurrentHasKeyboardFocus();
    void _get_CurrentIsKeyboardFocusable();
    void _get_CurrentIsEnabled();
    string CurrentAutomationId { [return: MarshalAs(UnmanagedType.BStr)] get; }
    string CurrentClassName { [return: MarshalAs(UnmanagedType.BStr)] get; }
    void _get_CurrentHelpText();
    void _get_CurrentCulture();
    void _get_CurrentIsControlElement();
    void _get_CurrentIsContentElement();
    void _get_CurrentIsPassword();
    void _get_CurrentNativeWindowHandle();
    void _get_CurrentItemType();
    void _get_CurrentIsOffscreen();
    void _get_CurrentOrientation();
    void _get_CurrentFrameworkId();
    void _get_CurrentIsRequiredForForm();
    void _get_CurrentItemStatus();
    UiaRect CurrentBoundingRectangle { get; }
}

[ComImport, Guid("14314595-b4bc-4055-95f2-58f2e42c9855"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IUIAutomationElementArray
{
    int Length { get; }
    IUIAutomationElement GetElement(int index);
}

[ComImport, Guid("fb377fbe-8ea6-46d5-9c73-6499642d3059"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IUIAutomationInvokePattern { void Invoke(); }

[ComImport, Guid("619be086-1f4e-4ee4-bafa-210128738730"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IUIAutomationExpandCollapsePattern { void Expand(); void Collapse(); }

static class UiaIds
{
    public const int AutomationIdProperty = 30011;
    public const int InvokePattern = 10000;
    public const int ExpandCollapsePattern = 10005;
    public const int ScopeDescendants = 4;
    public const int EditControl = 50004, DocumentControl = 50030;
    public const int ButtonControl = 50000, MenuItemControl = 50011, ListItemControl = 50007, SplitButtonControl = 50031, TabItemControl = 50019;
}
