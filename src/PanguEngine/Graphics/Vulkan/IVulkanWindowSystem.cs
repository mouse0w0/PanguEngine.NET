using PanguEngine.Windowing;
using Silk.NET.Vulkan;

namespace PanguEngine.Graphics.Vulkan;

/// <summary>Provides Vulkan loader and surface operations for the selected window system.</summary>
internal interface IVulkanWindowSystem
{
    /// <summary>Makes Vulkan available to the window system before querying instance extensions.</summary>
    void LoadLibrary();

    /// <summary>Gets the Vulkan instance extensions required to present to this window system.</summary>
    string[] GetInstanceExtensions();

    /// <summary>Creates the surface that the window's presenter owns.</summary>
    SurfaceKHR CreateSurface(Instance instance, PlatformWindow window);

    /// <summary>Releases a surface after its swapchain is gone and before its native window is destroyed.</summary>
    void DestroySurface(Instance instance, SurfaceKHR surface);

    /// <summary>Releases the window system's reference to Vulkan after the instance is destroyed.</summary>
    void UnloadLibrary();
}