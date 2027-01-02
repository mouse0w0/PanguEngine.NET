using System.Runtime.InteropServices;
using PanguEngine.Desktop.Sdl;
using PanguEngine.Windowing;
using SDL;
using Silk.NET.Vulkan;

namespace PanguEngine.Graphics.Vulkan.Sdl;

/// <summary>Connects SDL windows to the Vulkan instance used for presentation.</summary>
internal sealed unsafe class SdlVulkanWindowSystem : IVulkanWindowSystem
{
    /// <summary>The flags required on every SDL window that presents through Vulkan.</summary>
    internal const SDL_WindowFlags WindowFlags = SDL_WindowFlags.SDL_WINDOW_VULKAN;

    /// <inheritdoc/>
    public void LoadLibrary()
    {
        if (!SDL3.SDL_Vulkan_LoadLibrary((byte*)null))
            throw new InvalidOperationException($"SDL Vulkan loader initialization failed: {SDL3.SDL_GetError()}");
    }

    /// <inheritdoc/>
    public string[] GetInstanceExtensions()
    {
        uint count = 0;
        var extensions = SDL3.SDL_Vulkan_GetInstanceExtensions(&count);
        if (extensions is null)
            throw new InvalidOperationException($"SDL Vulkan instance extension query failed: {SDL3.SDL_GetError()}");

        var names = new string[count];
        for (var i = 0; i < count; i++)
            names[i] = Marshal.PtrToStringUTF8((nint)extensions[i])!;
        return names;
    }

    /// <inheritdoc/>
    public SurfaceKHR CreateSurface(Instance instance, PlatformWindow window)
    {
        VkSurfaceKHR_T* surface;
        if (!SDL3.SDL_Vulkan_CreateSurface(((SdlWindow)window).NativeWindow,
                (VkInstance_T*)(void*)instance.Handle, null, &surface))
            throw new InvalidOperationException($"SDL Vulkan surface creation failed: {SDL3.SDL_GetError()}");

        return new SurfaceKHR { Handle = (ulong)surface };
    }

    /// <inheritdoc/>
    public void DestroySurface(Instance instance, SurfaceKHR surface) =>
        SDL3.SDL_Vulkan_DestroySurface((VkInstance_T*)(void*)instance.Handle, (VkSurfaceKHR_T*)surface.Handle, null);

    /// <inheritdoc/>
    public void UnloadLibrary() => SDL3.SDL_Vulkan_UnloadLibrary();
}