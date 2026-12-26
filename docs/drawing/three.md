# SoloUI.Three in C#

`SoloUI.Three` is a C# implementation of a subset of the Three.js object model, included in the SoloUI assembly. It uses OpenTK and a desktop OpenGL 4.1 context. Start with the [runnable GPUWindow example](gpu-window.md). Its `using T = SoloUI.Three;` alias keeps 3D classes distinct from drawing and UI types.

## Build and update a scene

Create a `Scene`, add lights and meshes, and set the view's `Camera` and `Scene`. Use a `Group` for objects that move together. A mesh combines a `BufferGeometry` with a material. Multiple meshes can share geometry. The generic `Mesh<TGeometry, TMaterial>` retains the concrete types. Use `MeshBasicMaterial` for unlit surfaces and `MeshStandardMaterial` for lighting, roughness, metalness and environment maps.

Vectors, colors, matrices, Euler angles and quaternions are mutable reference objects. `Copy` writes into the receiver. `Clone` creates an independent object. Angles are radians except for the perspective camera's vertical field of view in degrees. Cameras face local negative Z. Use `UpdateProjectionMatrix()` after changing the lens. Refresh world matrices before picking outside the normal render pass.

For many objects with the same geometry and material, add one instanced mesh to the example's scene before `app.Run`.

```csharp
var markers = new T.InstancedMesh<T.BoxGeometry, T.MeshBasicMaterial>(
    new T.BoxGeometry(.12, .12, .12), new T.MeshBasicMaterial(), 32);
var transform = new T.Matrix4();
var position = new T.Vector3();
var rotation = new T.Quaternion();
var scale = new T.Vector3(1, 1, 1);
for (int i = 0; i < markers.Count; i++)
{
    double angle = i * Math.Tau / markers.Count;
    position.Set(1.8 * Math.Cos(angle), 1.8 * Math.Sin(angle), 0);
    markers.SetMatrixAt(i, transform.Compose(position, rotation, scale));
    markers.SetColorAt(i, new T.Color(i % 2 == 0 ? 0xffbb44 : 0x55ccff));
}
markers.ComputeBoundingSphere();
scene.Add(markers);
```

The constructor reserves capacity. `Count` selects the visible prefix and cannot exceed that capacity. Refresh bounds after moving instances. Retain the application ID for each slot so a `Raycaster` hit's `InstanceId` maps back to the correct object after compaction. For repeated fittings, the packed-parent overload of `SetMatrixAt` applies a local translation and scale. `GeometryBatch.DrawInstancesOf` draws another geometry with a mesh's transforms and colors.

## Assets and buffers

Use `GLTFLoader.LoadAsync(path)` or `GLTFLoader.Parse(bytes)` for the supported binary glTF subset. Each named node needs one indexed triangle primitive with baked transforms, packed float XYZ and UV data, normalized unsigned-short RGBA and unsigned-short indices. The loader preserves node extras in the geometry's `UserData`. Assign your own materials. Convert assets with hierarchies, skinning or other layouts before loading them.

Set attributes with `BufferGeometry.SetAttribute` and indices with `SetIndex`. `ShareStreams()` shares the underlying attributes. When editing an attribute's array, set `NeedsUpdate = true`. For custom float instance attributes, `AddUpdateRange(start, count)` uses component offsets and counts. Interleaved quad records use `InstancedInterleavedBuffer<float>` and `InstanceBatch`. `TriangleTree` stores an indexed mesh hierarchy in a floating-point texture for custom intersection shaders. Rebuild it if the source geometry changes.

## Explicit passes and shaders

The built-in view owns its renderer. When you need your own pass order, leave `view.Scene` unset, create a `WebGLRenderer` with the context current and call `Render(scene, camera)` in `BeforeRender`. The compatibility entry point `WebGPURenderer(forceWebGL: true)` also uses desktop OpenGL. WebGPU and the JavaScript TSL runtime are outside this API.

Write custom shaders in GLSL 410 core. `ShaderMaterial.Define<T>` returns a typed uniform handle. Update its `Value` between draws. `MeshStandardNodeMaterial.SurfaceShader` supplies a GLSL function body that can modify `base`, `n`, `lightEmission`, `surfaceMetalness` and `surfaceRoughness`. The shader has separate `positionGeometry`, `geometryColor` and `instanceTint` inputs. `Node<T>` carries a translated shader expression.

Use `RenderTarget` for offscreen color and depth, with `Samples = 4` where the edges of meshes shall be smooth, `RenderScope` for nested passes and `WebGLCubeRenderTarget` for cube faces. Keep intermediate output linear with `ColorSpace.None`. A final `RenderPipeline` can apply bloom, vignette, ACES filmic tone mapping and sRGB encoding. Apply display encoding once. Avoid pixel reads during steady-state presentation.

`WebGLCubeRenderTarget.RenderFaces` redraws all six faces in `+X`, `-X`, `+Y`, `-Y`, `+Z`, `-Z` order and generates mipmaps by default. To refresh one face while preserving the others, call `RenderFace(face, draw)` with a zero-based face index from 0 to 5. It does not rebuild mipmaps by default. After updating the final face in a set, pass `mipmaps: true` once to regenerate the cube mip chain.

Dispose your renderer, textures, passes and targets in the owning view's `Releasing` callback. `renderer.Release(geometry)` drops that renderer's GPU buffers for one geometry. Its managed attributes can still be used by other meshes.
