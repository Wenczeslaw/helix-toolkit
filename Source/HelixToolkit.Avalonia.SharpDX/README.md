# Wenczeslaw.HelixToolkit.Avalonia.SharpDX

Unofficial **Avalonia 12 (`12.0.0+`)** port of `HelixToolkit.Avalonia.SharpDX`, forked from [helix-toolkit/helix-toolkit](https://github.com/helix-toolkit/helix-toolkit) (MIT License).

This package keeps the original assembly name (`HelixToolkit.Avalonia.SharpDX`), namespaces, and XAML/avares URIs (`avares://HelixToolkit.Avalonia.SharpDX/...`) and depends on the official NuGet packages `HelixToolkit.SharpDX` (`3.1.2`) and `HelixToolkit.Maths` (`3.1.2`), so you only need this single fork package.

## Compatibility

- **Avalonia**: `12.0.0` or newer (tested against `12.0.0` and `12.2.2`)
- **Target Framework**: `net8.0`
- **Platform**: **Windows only** (Direct3D 11 + Avalonia GPU composition interop)
- **Core HelixToolkit**: Official `HelixToolkit.SharpDX 3.1.2` & `HelixToolkit.Maths 3.1.2` (same strong-name key, all default compiled shaders embedded)

## Changes Compared to Official `3.1.2`

- Upgraded from Avalonia 11 to Avalonia 12 (`12.0.0` lower bound; removed `net48` and `Avalonia.Diagnostics`; updated `Avalonia.Labs.CommandManager` to `12.0.0`).
- **Triple-buffered non-blocking swapchain**: Replaced single-buffered blocking `KeyedMutex` acquisition that caused UI-thread timeout stalls and high idle CPU.
- **Mouse wheel zoom fix**: Reads `Delta.Y` (Avalonia notch units `±1.0`, scaled by `0.12f`) instead of `Delta.X * 0.001f`.
- **Middle-button pan fix**: Restored default `MiddleButton` drag binding for `ViewportCommands.Pan` (in addition to `Shift + RightButton`).
- **Stuck right-button rotate fix**: Subscribed `OnMouseUp` to `PointerReleased` (with `handledEventsToo: true`) and handled `PointerCaptureLost`, ensuring gestures always release pointer capture and stop cleanly.
- **`ViewportExtensions.Project` fix**: Fixed infinite self-recursion (`StackOverflowException`) when projecting `Vector3` / `Point3D` points.

## Installation

```bash
dotnet add package Wenczeslaw.HelixToolkit.Avalonia.SharpDX
```

## Setup

Include `Generic.axaml` in your `App.axaml`:

```xml
<Application xmlns="https://github.com/avaloniaui"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
             x:Class="YourApp.App">
  <Application.Styles>
    <FluentTheme />
  </Application.Styles>

  <Application.Resources>
    <ResourceDictionary>
      <ResourceDictionary.MergedDictionaries>
        <ResourceInclude Source="avares://HelixToolkit.Avalonia.SharpDX/Styles/Generic.axaml" />
      </ResourceDictionary.MergedDictionaries>
    </ResourceDictionary>
  </Application.Resources>
</Application>
```

## Basic Usage & Custom Mouse Gestures

Default gestures support:
- **Right drag**: Rotate
- **Middle drag** or **Shift + Right drag**: Pan
- **Mouse wheel**: Zoom
- **Ctrl + E**: Zoom extents

To customize mouse bindings, disable default gestures (`UseDefaultGestures="False"`) and invoke `ViewportCommands` yourself:

```xml
<hx:Viewport3DX x:Name="viewport"
                xmlns:hx="http://helix-toolkit.org/avalonia/SharpDX"
                UseDefaultGestures="False"
                EffectsManager="{Binding EffectsManager}"
                Camera="{Binding Camera}" />
```

```csharp
using Avalonia.Input;
using HelixToolkit.Avalonia.SharpDX;

viewport.PointerPressed += (_, e) =>
{
    var point = e.GetCurrentPoint(viewport).Properties;
    if (point.IsRightButtonPressed && e.KeyModifiers == KeyModifiers.None)
    {
        ViewportCommands.Rotate.Execute(e, viewport);
    }
    else if (point.IsMiddleButtonPressed && e.KeyModifiers == KeyModifiers.None)
    {
        ViewportCommands.Pan.Execute(e, viewport);
    }
};
```

## Migrating Back to Official HelixToolkit

Because `AssemblyName`, namespaces, XAML URIs, and core `HelixToolkit.SharpDX` dependencies remain unchanged, once upstream publishes an official Avalonia 12 release you can migrate back simply by swapping the package reference in your `.csproj`:

```xml
<!-- Remove -->
<PackageReference Include="Wenczeslaw.HelixToolkit.Avalonia.SharpDX" Version="3.1.2" />

<!-- Replace with -->
<PackageReference Include="HelixToolkit.Avalonia.SharpDX" Version="<official-avalonia12-version>" />
```

No C# or AXAML code changes are required.

## Attribution & License

This package is derived from [helix-toolkit/helix-toolkit](https://github.com/helix-toolkit/helix-toolkit) (original authors: JeremyAnsel, Lunci, objo, and contributors) and distributed under the same **MIT License**. See `LICENSE` in the package root.

Source & issues for this fork: [https://github.com/Wenczeslaw/helix-toolkit](https://github.com/Wenczeslaw/helix-toolkit).
