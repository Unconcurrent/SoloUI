# Live designer

Run the Debug Component Showcase with `--design-demo` and press F12 in the sample window. The
companion shows the original window's controls and their editable properties. Click a
control in the original window to select it. Drag the body of a positioned control
to move it, or grab any visible part of a corner handle to resize it. Select the
Window or click empty canvas space to edit the Window itself.

## Select and edit several controls

Shift-click or Ctrl-click a control to add it or remove it. On macOS you can also
use Command-click. The last control added is primary and shows the resize grips.
Selecting a container includes its contents in a move, so the container and one
of its descendants cannot be separate members of the same selection.

Drag a rectangle across empty window space or the background of a container to
select the controls it touches in that container. To move the container itself,
select it first. Ctrl+A selects siblings. Escape cancels a drag or clears the
selection. Use Command in place of Ctrl for keyboard shortcuts on macOS.

Drag a selected control to move the group or drop it into another container.
Arrow keys move positioned controls one logical unit, or ten with Shift. Drag a
primary grip to resize on axes that all selected controls can change. A Grid
or StackPanel controls the placement of its children.

The Inspector shows common editable values. A mixed row shows the primary
value until you apply a value to the group. Each control keeps its own name.
Use Ctrl+C, Ctrl+X and Ctrl+V to copy, cut and paste, or Delete to remove the
selection. Each group edit updates generated C# and takes one Ctrl+Z to undo.
Ctrl+Shift+Z redoes the edit.

## Resize a control

Each grip uses the selected control's actual layout and size limits. A corner can
change one axis even when the other is fixed. Pause over a grip or read Width and
Height under Layout in the Inspector to see what controls each axis and what to
change. An outlined grip is inactive. Hover there for the reason, such as Dock Fill.
A zero request keeps an axis automatic. Dragging the other axis leaves that request
at zero and previews any reflow it causes. Resizing a ProgressBar changes
its layout box and the track's width. Its stock track stays at most four logical
units thick even if the box is taller.

## Compact Window Designer

Select the control on the canvas or choose it in the control list. The selected
name and window context stay visible while you edit. Use Sections to jump to Layout
or Appearance. The footer keeps Undo and Redo in reach. Actions contains commands
for the current selection and lets you open the Outline when you need it.

## Rendered previews in the redesigned workflow

Use these requirements when reviewing the redesigned Designer. From the first visible motion, show the actual rendered control at its proposed
location and size. This applies to moving a control already on the canvas and
placing a component from the Toolbox. A border or handles may accompany the
rendered content.

The visible Toolbox component replaces the separate Place and Drag buttons.
Click it to select it and arm placement. Show the plus cursor in the Toolbox and
the edited window while placement is armed. Over a compatible canvas position,
show the rendered component at its proposed position and size before the click
commits placement.

Hovering an idle draggable component shows an open hand. Drag directly from the
component to see it follow the pointer with a grabbing hand. As it enters the
canvas, show its content and appearance at the resolved placement position and
size. Escape cancels the active gesture and restores the ordinary canvas and
cursor state.

Verify the Window Designer and Toolbox separately in the Component Showcase Designer Demo,
then play the combined authoring workflow. Include an existing stock control and
the registered PriorityBadge, first motion, actual placement geometry, cancellation,
Undo and a fresh reopen. Check the visible cursor and rendered preview as well
as the saved result. A path that cannot show the rendered preview remains an
unmet acceptance case.

Valid Inspector edits apply as you type, step a number, or pick a choice. The
control and its generated C# update without waiting for Enter. Incomplete or
invalid text stays in the field without changing the control. Escape discards
that draft. If the application changes the same value during an edit, review
the Inspector message before applying again. Undo restores the previous value
and its startup declaration. Choose the editor's default option to restore
inheritance or automatic sizing where available.

When you select another control, the Inspector finishes a valid draft. If the
draft needs attention, the current selection stays in place so you can finish
the edit or press Escape in the editor.

The companion groups declared properties under Layout, Appearance, Content,
Behavior and References. Type an exact numeric value or use the step arrows. Drag
a position or size label sideways to adjust the pair in one Undo step. Layout
editors offer docking edges and a single, paired or four-edge thickness.
Appearance colors accept #RRGGBB or #AARRGGBB. Fonts take family, logical size,
integer weight and style. Grid column widths and row heights offer Fit content,
Fixed size or Share space. A share weight divides the remaining space in proportion
to the other weights. Unset column widths share the available width; unset row
heights fit their contents. The Inspector explains any column-count constraint.
Edit ComboBox items by selecting a row. Add, remove and reorder items directly
in the list. Invalid input leaves the previous value in place and shows an error.

The paired designer partial starts a recording with `BeginDesignInitialization()` inside
`InitializeComponent`. Call `InitializeComponent` from the handwritten window constructor. The generated method
completes the recording after construction and binding, and abandons it if
initialization fails. The designer uses the recorded file path and writes the
partial automatically after a finished edit. The next ordinary rebuild and
restart use the new declarations.

Generated C# uses ordinary identifiers and adds the `@` prefix only where C# needs
it, such as a keyword used as a name. Literal text keeps its original contents.

Use `DesignCatalog.Register` to include a custom type's static `DesignInfo` table.
Register custom draft editors with `RegisterEditor` and the ordinary typed
`CellEditorBinding<T>` contract. The Component Showcase Badge shows a custom enum property
edited by a ComboBox, with the typed value emitted into the partial.

The default event comes from the type's design table. Applications that opt in with
`EnableEventStubs` use a paired handwritten partial with a file-scoped namespace.
Double-clicking an unbound control appends one empty named handler to that file. The
normal rebuild makes the handler callable. The generated partial records its binding.
Adding a PaintBox stub does not add a live painter. After rebuild the application
handler can paint any content, so the Designer cannot infer an exact drag preview
from the event. You can still edit Size or provide the exact projection below.

## Preview application-defined layout

Use `DesignCatalog.RegisterLayoutProjection` when moving or resizing a control
also changes application-owned layout or drawing. Register each operation for
the exact owner and subject, and include all affected branches. The projection
receives the proposed request and settled inputs. Return the logical bounds
relative to each participant's prospective parent. Supply any affected stock
`PaintBox` content as ordered local fills, icons with resolved tints, and
immutable drawing sequences. Use one drawing builder for ordinary paint and held
preview. If the builder takes the control's settled size, pass that size in its
ordinary Paint handler and the projected settled size to the same builder from the
registration. Send the resulting `DrawingSequence` to `Canvas.DrawSequence` for
ordinary paint and `DesignLayoutProjection.DrawSequence` for preview. Commands stay
in control-local coordinates. A fixed sequence is replayed at that origin and
clipped, never stretched to the proposed size.

Compute the projection on the dispatcher without changing live controls or
running their layout and paint callbacks. Call `Invalidate` on the registration
when application inputs change, including changes while the pointer is still.
Dispose it to revoke the preview. Register again for a new showing or attachment.
On release the Designer applies the ordinary request and checks the resulting
geometry before saving the edit.

## Start an empty window

From a SoloUI source checkout, install the template and supply the checkout's
absolute path when creating the project.

```sh
dotnet new install ./templates/SoloUIDesignedWindow
dotnet new soloui-designed-window -n MyWindowApp --SoloUIRoot /path/to/SoloUI
dotnet run --project MyWindowApp
```

Press F12 in the Debug application. The generated controls and named handlers
compile in Release with the same runtime package boundary. The Release project
has no reference to the designer assembly.
