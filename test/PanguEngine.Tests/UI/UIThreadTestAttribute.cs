using System.Reflection;
using Xunit.v3;

namespace PanguEngine.Tests.UI;

[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class)]
public sealed class UIThreadTestAttribute(bool initialize = true, bool loadFont = false) : BeforeAfterTestAttribute
{
#if DEBUG
    public const string? DebugOnly = null;
#else
    public const string DebugOnly = "UI thread diagnostics are enabled only in Debug builds.";
#endif

    private UIToolkitTestContext? _context;

    public bool Initialize { get; } = initialize;

    public override void Before(MethodInfo methodUnderTest, IXunitTest test)
    {
        if (Initialize && methodUnderTest.GetCustomAttribute<UIThreadTestAttribute>()?.Initialize != false)
            _context = loadFont ? new TextTestContext() : new UIToolkitTestContext();
    }

    public override void After(MethodInfo methodUnderTest, IXunitTest test)
    {
        _context?.Dispose();
        _context = null;
    }
}