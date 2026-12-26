# Terun 特性

在脚本的字段上加 `[Terun]`，它的值就会自动录制，不需要调用 `RerunManager`。只有这一个特性，录成什么由值的类型决定。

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

| `[Terun]` 加在 | 录成 |
|---|---|
| `string` 字段或属性 | 文字日志 |
| 数值：`float`、`double` 和所有整数类型 | 标量 |
| `Transform` 或 `GameObject` | 该物体的位姿。为空时不录 |
| 类 | 脚本所在物体的位姿 |

| 参数 | 含义 | 默认值 |
|---|---|---|
| Entity path | 在 Viewer 里的位置。`a/b` 和 `/a/b` 相同 | 必填 |
| `Hz` | 每秒录几次。`0` 表示每帧 | `10` |
| `Level` | 文字日志的级别，例如 `"WARN"`。其他类型不使用 | `"INFO"` |

## 要求

- 类是 `partial`，并且直接或间接继承 `MonoBehaviour`。它不能是泛型类，也不能写在另一个类里面。
- 字段或属性不是 `static`，属性要有 `get`。
- 脚本不属于 assembly definition（`.asmdef`）。打包时生成的代码在 `Assembly-CSharp` 中，如果脚本属于别的程序集，打包会停止并说明原因。Editor 脚本和测试脚本会被忽略。
- 场景里有正在录制的 `RerunManager`。它每秒查找一次启用中的 `[Terun]` 脚本。
- 子类和父类都用了 `[Terun]` 时，只录子类的值。
- 回放时，只有路径正好是物体在层级中的位置（例如 `world/Player`）才能自动找到物体。其他路径请在 **Replay Targets** 里指定。

## 从 `[RerunLog]` 换到 `[Terun]`

`[Terun]` 取代旧版本的三个特性。在你的脚本里替换：

| 原来 | 现在 |
|---|---|
| `[RerunLog(` | `[Terun(` |
| `[RerunScalar(` | `[Terun(` |
| `[RerunTransform(` | `[Terun(` |
| 这些特性里的 `RateHz =` | `Hz =` |

请删除 `Assets/Samples` 里旧的 **Generated RerunLog** 示例。旧版本生成在 `Assets/Scripts/Generated/RerunLog` 里的文件会由本包自动删除。

## 工作方式

- 在 Editor 里，源码生成器在 Unity 编译时补全你的类。
- 打包 Player 之前，本包把同样的代码写到 `Assets/Scripts/Generated/Terun`，并写出 `Assets/Terun_link.xml`，让 IL2CPP 保留你的类。

生成的成员以 `Terun_` 开头，请不要自己调用。

## 编译错误

| 错误 | 处理 |
|---|---|
| `TERUN001` | 给类加上 `partial`。 |
| `TERUN004` | 每个带 `[Terun]` 的字段单独声明，不要写成 `float _a, _b;`。 |
| `TERUN006` | 不支持这个类型。可以录 `string`、数值、`Transform` 和 `GameObject`。 |
| `TERUN007` | 把类移到外层，或去掉类型参数。 |
| `TERUN008` | 改正 entity path。它不能为空，也不能包含 `//`。 |
| `TERUN009` | `Hz` 必须是有限的数。每帧录制请用 `0`。 |
| `TERUN014` | 使用非 `static` 的字段或属性。属性要有 `get`，不能带参数。 |
| `TERUN023` | `[Terun]` 只能用在继承 `MonoBehaviour` 的类里。 |
