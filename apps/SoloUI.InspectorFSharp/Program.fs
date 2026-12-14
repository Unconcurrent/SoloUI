open System
open System.Drawing
open SoloUI
open SoloUI.Controls
open SoloUI.Inspection

let run () = task {
    use host = new HeadlessApplication()
    let button = new Button(Name = "Orders", Text = "Orders", Dock = Edges.Top)
    use window = new Window(Name = "OrderEditor")
    window.Controls.Add(button)
    host.Show(window, SizeF(390.0f, 844.0f))
    let! discovered = host.CompleteAsync(
        host.Inspector.ExecuteAsync("""{"operation":"tree"}"""), TimeSpan.FromSeconds(1.0)).AsTask()
    Console.WriteLine(discovered)
    let! acted = host.CompleteAsync(
        host.Inspector.ExecuteAsync("""{"operation":"input","name":"Orders","input":"click"}"""),
        TimeSpan.FromSeconds(1.0)).AsTask()
    Console.WriteLine(acted)
}

[<EntryPoint>]
let main _ =
    run().GetAwaiter().GetResult()
    0
