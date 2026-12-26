# Terun Attribute

`[Terun]` records a value of your script without a call to `RerunManager`. There is one attribute for everything. The type of the value decides what is recorded.

```csharp
using Unity.RerunSDK.Unity;
using UnityEngine;

[Terun("world/player", Hz = 30f)]
public partial class PlayerDebug : MonoBehaviour
{
    [Terun("logs/player", Hz = 1f)]
    private string _status = "ready";

    [Terun("metrics/player_speed")]
    public float Speed { get; private set; }

    [SerializeField, Terun("world/target")]
    private Transform _target;

    private void Update()
    {
        Speed = Time.deltaTime > 0f ? 1f / Time.deltaTime : 0f;
        _status = $"frame {Time.frameCount}";
    }
}
```

| `[Terun]` on | Recorded as |
|---|---|
| A `string` field or property | Text log |
| A number: `float`, `double` and all integer types | Scalar |
| A `Transform` or `GameObject` | Pose of this object. Nothing is recorded while it is empty. |
| The class | Pose of the object that has the script |

| Option | Meaning | Default |
|---|---|---|
| Entity path | Where the value appears in the Viewer. `a/b` and `/a/b` are the same. | Required |
| `Hz` | How often the value is recorded per second. `0` means every frame. | `10` |
| `Level` | Level of a text log, for example `"WARN"`. Other values do not use it. | `"INFO"` |

## Requirements

- The class is `partial` and inherits `MonoBehaviour`, directly or through another class. It is not generic and not inside another class.
- The field or property is not `static`. A property needs a `get`.
- The script does not belong to an assembly definition (`.asmdef`). Player builds generate their code in `Assembly-CSharp`, and they stop with an explanation if a script belongs to another assembly. Scripts for the Editor and for tests are ignored.
- A `RerunManager` in the scene is recording. It finds active scripts with `[Terun]` once per second.
- If a class and its base class both use `[Terun]`, only the values of the derived class are recorded.
- A [replay](13_Replay.md) does not know which object a `[Terun]` path belongs to. It finds the object if the path is its place in the hierarchy, like `world/Player`. Otherwise choose it in **Replay Targets**.

## From `[RerunLog]` to `[Terun]`

`[Terun]` replaces three attributes of earlier versions. Replace these texts in your scripts:

| Before | Now |
|---|---|
| `[RerunLog(` | `[Terun(` |
| `[RerunScalar(` | `[Terun(` |
| `[RerunTransform(` | `[Terun(` |
| `RateHz =` in these attributes | `Hz =` |

Delete old copies of the **Generated RerunLog** sample in `Assets/Samples`. The package deletes the files that earlier versions generated in `Assets/Scripts/Generated/RerunLog`.

## How It Works

- In the Editor, a source generator completes your class while Unity compiles it.
- Before a Player build, the package writes the same code to `Assets/Scripts/Generated/Terun`, and `Assets/Terun_link.xml` so that IL2CPP keeps your classes.

The generated members start with `Terun_`. Do not call them yourself.

## Compiler Errors

| Error | What to do |
|---|---|
| `TERUN001` | Add `partial` to the class. |
| `TERUN004` | Declare every field with `[Terun]` on its own, not `float _a, _b;`. |
| `TERUN006` | The type is not supported. Record a `string`, a number, a `Transform` or a `GameObject`. |
| `TERUN007` | Move the class out of the other class, or remove its type parameters. |
| `TERUN008` | Correct the entity path. It must not be empty or contain `//`. |
| `TERUN009` | `Hz` must be a finite number. Use `0` for every frame. |
| `TERUN014` | Use a field or property that is not `static`. A property needs a `get` and no parameters. |
| `TERUN023` | Use `[Terun]` only in a class that inherits `MonoBehaviour`. |
