// Native calls in the platform layer pass only blittable types, so the runtime never generates marshalling code.
[assembly: System.Runtime.CompilerServices.DisableRuntimeMarshalling]

// Assembly-wide attributes live only in this file. The library tests drive internal frame, paint and platform entry points.
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("SoloUI.Tests")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("SoloUI.ComponentShowcase")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("SoloUI.Designer")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("SoloUI.Website")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("SoloUI.Terminal")]
