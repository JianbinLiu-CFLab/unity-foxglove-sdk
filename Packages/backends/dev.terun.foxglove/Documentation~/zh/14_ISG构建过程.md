---
title: ISG 构建过程
tags:
  - unity
  - foxglove
  - source-generator
  - il2cpp
status: active
---

# 1. ISG 构建过程

> [!abstract] 一句话结论
> `Terun` 的 partial class 由 Roslyn Analyzer 在 Editor 和 Player 编译时生成。`.asmref` 让 analyzer 归入运行时程序集，因此所有引用它的程序集都会得到生成代码，不再需要写物理 `.g.cs` 文件。

## 1.1 目的

这份文档用于说明 `Terun` Incremental Source Generator（ISG）在 Unity Foxglove SDK 中的构建、加载、生成和 IL2CPP 兼容方案。

它重点回答四个问题：

1. Unity 在哪些程序集里运行 analyzer？
2. 为什么 analyzer 目录里要放 `.asmref`？
3. 构建前的步骤还负责什么？
4. 之后维护 `[Terun]`、source generator、build preprocess 时要注意什么？

## 1.2 应用场景

`Terun` 面向的是 Unity 调试数据快速发布场景。用户只需要给字段或属性加 attribute，就能把对象状态发布到 Foxglove。

典型场景：

- 发布位置、速度、健康值、状态机状态等轻量 debug topic。
- 给 Demo、样例、调试工具快速补 `/debug/*` 数据流。
- 在不手写 publisher class 的情况下观察 Unity 对象运行状态。
- 在 Editor 和 IL2CPP Player 中保持同一套调试发布行为。

示例：

```csharp
using UnityEngine;
using Terun;
using Unity.FoxgloveSDK.Components;

public partial class TestLog : MonoBehaviour
{
    [Terun("/debug/position")]
    private Vector3 _pos;

    [Terun("/debug/health", Hz = 5)]
    private float _health = 100f;

    private void Update()
    {
        _pos = transform.position;
    }
}
```

期望效果：

- 编译时在内存中生成 `TestLog_Terun.g.cs`。
- `TestLog` 自动实现 `IFoxgloveLogSource`。
- 运行时 `FoxgloveLogHub` 自动发现 source。
- Foxglove Topics 面板出现 `/debug/position` 和 `/debug/health`。

## 1.3 当前方案

1. Editor 和 Player 编译都由 Roslyn Analyzer 在内存中生成 partial class。
2. analyzer 目录里的 `.asmref` 决定哪些程序集得到生成代码（见第 2 节）。
3. BuildPlayer 前运行 `TerunBuildPreprocess`，刷新 manifest、schema info 和 `Terun_link.xml`。

> [!warning] 不要只验证 Editor
> 改动 analyzer 或 `.asmref` 后，还要确认 Player assembly 包含 `IFoxgloveLogSource` 实现。

# 2. Analyzer 的作用范围

Unity 按 analyzer DLL 所在的程序集决定作用范围：DLL 位于某个 asmdef（或指向它的 `.asmref`）之下时，只对该程序集以及直接或间接引用它的程序集运行。

早期版本的 DLL 位于 `Unity.FoxgloveSDK.Editor` 之下，造成两个问题：

- 自定义 asmdef 不引用 Editor 程序集，`[Terun]` 得不到生成代码，也没有报错。
- Player 编译不包含 Editor 程序集，所以没有任何程序集运行 analyzer，只能在构建前写物理 `.g.cs` 文件；这些文件属于 `Assembly-CSharp`，无法补全其他程序集的 partial class。

现在 `analyzers/` 目录里的 `.asmref` 指向运行时程序集：

| 包 | `.asmref` | 指向 |
|---|---|---|
| SDK | `Unity.FoxgloveSDK.Analyzers.asmref` | `Unity.FoxgloveSDK` |
| ROS2 Bridge | `Unity2Foxglove.Ros2Bridge.Analyzers.asmref` | `Unity2Foxglove.Ros2Bridge` |
| ROS 2 For Unity | `Unity2Foxglove.Ros2ForUnity.Analyzers.asmref` | `Unity2Foxglove.Ros2ForUnity` |

自定义 asmdef 只需引用所用功能对应的运行时程序集。

# 3. 组件结构

## 3.1 Runtime 组件

### 3.1.1 `[Terun]` attribute

路径：

```text
Packages/backends/dev.terun.foxglove/Runtime/Components/Attributes/TerunAttribute.cs
```

用途：

- 标注需要发布的字段或属性。
- 声明 topic。
- 可选声明 `Hz` 和 `SchemaName`。
- 允许 schemaless JSON topic。

### 3.1.2 `FoxgloveLogHub`

路径：

```text
Packages/backends/dev.terun.foxglove/Runtime/Components/Terun/FoxgloveLogHub.cs
```

用途：

- 定义 `IFoxgloveLogSource`。
- 运行时自动创建 hub singleton。
- 扫描场景中的 `MonoBehaviour`。
- 找到实现 `IFoxgloveLogSource` 的对象。
- 按 topic 独立频率调用 `FoxgloveLog_Publish`。

## 3.2 Editor Source Generator 组件

### 3.2.1 ISG 源码

路径：

```text
Packages/backends/dev.terun.foxglove/Editor/SourceGenerators/src/FoxgloveLogSourceGenerator/FoxgloveLogSourceGenerator.cs
```

用途：

- 实现 `IIncrementalGenerator`。
- 使用 `CreateSyntaxProvider` 扫描 `[Terun]`。
- 生成 partial class。
- 生成 `IFoxgloveLogSource` 接口实现。

注意：

- Unity 6000.3.x 内置 Roslyn 约为 4.2.x。
- 不要使用 Roslyn 4.3+ 才支持的 `ForAttributeWithMetadataName`。

### 3.2.2 Analyzer DLL

路径：

```text
Packages/backends/dev.terun.foxglove/Editor/SourceGenerators/analyzers/dotnet/cs/FoxgloveLogSourceGenerator.dll
```

用途：

- 被 Unity Editor 编译链加载为 Roslyn Analyzer。
- 在 Editor 和 Player 编译中都会运行，是生成代码的唯一来源。

### 3.2.3 Analyzer `.meta`

路径：

```text
Packages/backends/dev.terun.foxglove/Editor/SourceGenerators/analyzers/dotnet/cs/FoxgloveLogSourceGenerator.dll.meta
```

关键要求：

```yaml
labels:
- RoslynAnalyzer
PluginImporter:
  validateReferences: 0
```

作用：

- `RoslynAnalyzer` label 让 Unity 把 DLL 当 analyzer/source generator 处理。
- `validateReferences: 0` 避免 Unity 按普通插件方式解析 Roslyn 依赖。

## 3.3 Build-time 文件生成组件

### 3.3.1 `TerunCodeGenerator`

路径：

```text
Packages/backends/dev.terun.foxglove/Editor/Terun/TerunCodeGenerator.cs
```

用途：

- 反射扫描项目脚本中的 `[Terun]`。
- 写出 manifest、descriptor 和 schema info。
- 写入前比较内容，内容不变则跳过写入。
- 删除旧版本写出的 `*_Terun.g.cs` 与 `*_TerunService.g.cs`。

### 3.3.2 `TerunBuildPreprocess`

路径：

```text
Packages/backends/dev.terun.foxglove/Editor/Terun/TerunBuildPreprocess.cs
```

用途：

- 实现 `IPreprocessBuildWithReport`。
- `BuildPlayer` 前自动调用 `TerunCodeGenerator`。
- 生成 `Terun_link.xml`，防止 IL2CPP 裁剪 `[Terun]` 类型。

# 4. Source Generator 构建规则

## 4.1 Roslyn 依赖规则

Unity 编译器进程自带 Roslyn。Generator DLL 被加载时，Roslyn 依赖由编译器进程提供。

因此不要把这些 DLL 放进 Unity 项目：

- `Microsoft.CodeAnalysis.dll`
- `Microsoft.CodeAnalysis.CSharp.dll`
- `System.Collections.Immutable.dll`

如果把它们复制到 Unity 项目中，Unity 会把它们当普通插件加载，容易出现版本冲突或引用解析失败。

## 4.2 `.csproj` 版本规则

`FoxgloveLogSourceGenerator.csproj` 应匹配 Unity 内置 Roslyn 版本。

当前策略：

- `TargetFramework` 使用 `netstandard2.0`。
- `Microsoft.CodeAnalysis.CSharp` 使用 4.2.x。
- `Microsoft.CodeAnalysis.Analyzers` 使用 3.3.x。
- `EnableDefaultCompileItems` 关闭，显式包含 `src/**/*.cs`。

示例：

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>netstandard2.0</TargetFramework>
    <LangVersion>9.0</LangVersion>
    <EnforceExtendedAnalyzerRules>true</EnforceExtendedAnalyzerRules>
    <IsRoslynComponent>true</IsRoslynComponent>
    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
  </PropertyGroup>

  <ItemGroup>
    <Compile Include="src\**\*.cs" />
  </ItemGroup>

  <ItemGroup>
    <PackageReference Include="Microsoft.CodeAnalysis.CSharp" Version="4.2.0" PrivateAssets="all" />
    <PackageReference Include="Microsoft.CodeAnalysis.Analyzers" Version="3.3.4" PrivateAssets="all" />
  </ItemGroup>
</Project>
```

## 4.3 `bin/obj` 重定向规则

Unity 会递归扫描 package 目录。`dotnet build` 默认生成的 `bin/`、`obj/` 如果留在 Unity 扫描范围内，Unity 可能加载中间产物并报错。

典型错误：

```text
Unable to resolve reference 'Microsoft.CodeAnalysis'
Unable to resolve reference 'Microsoft.CodeAnalysis.CSharp'
Unable to resolve reference 'System.Collections.Immutable'
```

解决方式是在 `Editor/SourceGenerators/Directory.Build.props` 中重定向输出：

```xml
<Project>
  <PropertyGroup>
    <SgBuildRoot>$(MSBuildThisFileDirectory)..\..\..\..\..\build\SourceGenerators\</SgBuildRoot>
    <BaseOutputPath>$(SgBuildRoot)</BaseOutputPath>
    <BaseIntermediateOutputPath>$(SgBuildRoot)obj\</BaseIntermediateOutputPath>
    <MSBuildProjectExtensionsPath>$(SgBuildRoot)obj\</MSBuildProjectExtensionsPath>
    <RestoreOutputPath>$(SgBuildRoot)obj\</RestoreOutputPath>
  </PropertyGroup>
</Project>
```

## 4.4 `src/` 隔离规则

`Editor/SourceGenerators/src/` 下的源码引用 Roslyn API，不能被 Unity 当普通 Editor 脚本编译。

使用 asmdef 隔离：

```json
{
  "name": "Unity.FoxgloveSDK.SourceGenerators",
  "references": [],
  "includePlatforms": [],
  "excludePlatforms": [],
  "allowUnsafeCode": false,
  "overrideReferences": true,
  "autoReferenced": false,
  "defineConstraints": ["UNITY_EXCLUDE_FROM_COMPILATION"],
  "noEngineReferences": true
}
```

`UNITY_EXCLUDE_FROM_COMPILATION` 是一个永远不定义的 symbol。这样 Unity 会跳过该 assembly，源码只供 `dotnet build` 使用。

# 5. Player 构建流程

```mermaid
flowchart TD
    A["BuildPlayer started"] --> B["TerunBuildPreprocess"]
    B --> C["TerunCodeGenerator scans Terun attributes"]
    C --> D["Write manifest, descriptor and schema info"]
    D --> E["Write Terun_link.xml"]
    E --> F["Player compiles with the Roslyn generators"]
    F --> G["IL2CPP Player contains IFoxgloveLogSource"]
```

# 6. 手动验收

## 6.1 Editor 验收

1. 打开 Unity Editor。
2. 等待脚本编译完成。
3. 确认 Console 没有 C# 编译错误。
4. 进入 Play Mode。
5. 连接 Foxglove：`ws://127.0.0.1:8765`。
6. 确认 Topics 面板出现 `/debug/position` 和 `/debug/health`。

## 6.2 IL2CPP 验收

1. 运行 `FoxgloveBuild.BuildWindowsIl2Cpp`。
2. 检查 build log 是否出现 `[TerunBuildPreprocess]`。
3. 运行 `build/Unity/WindowsIL2CPP/FoxgloveDemo.exe`。
4. 连接 Foxglove：`ws://127.0.0.1:8765`。
5. 确认 Topics 面板出现 `/debug/position` 和 `/debug/health`。
6. 观察 `/debug/position` 随对象位置变化。
7. 观察 `/debug/health` 按约 5 Hz 更新。

# 7. 排障清单

## 7.1 Editor 有 topic，Player 没有 topic

优先检查：

- 类是否为 `partial`，所在 asmdef 是否引用 `Unity.FoxgloveSDK`。
- build log 是否出现 `[TerunBuildPreprocess]`。
- Player assembly 是否包含 `IFoxgloveLogSource.FoxgloveLog_Publish`。

结论方向：

- 如果 Player assembly 没有实现，检查 `.asmref` 是否被导入以及编译日志中的生成器诊断。
- 如果实现存在但 Player 无 topic，再查 `FoxgloveLogHub` 扫描和 runtime 注册。

## 7.2 构建日志没有 preprocess 输出

优先检查：

- `TerunBuildPreprocess.cs` 是否位于 `Editor/` assembly。
- 是否实现 `IPreprocessBuildWithReport`。
- `callbackOrder` 是否正常。
- 文件是否被 asmdef 排除。

## 7.3 生成器出现 NRE

优先检查：

- schemaless topic 是否没有 `SchemaName`。
- `FirstOrDefault(...)` 后是否直接访问属性。
- 字段列表为空时是否有保护。

维护原则：

- schemaless 是合法输入。
- `SchemaName == ""` 必须被允许。
- 生成器不能因为没有 schema 而失败。

## 7.4 Unity 报 Roslyn 引用缺失

典型错误：

```text
Unable to resolve reference 'Microsoft.CodeAnalysis'
```

优先检查：

- `Editor/SourceGenerators/bin/` 是否存在。
- `Editor/SourceGenerators/obj/` 是否存在。
- `Directory.Build.props` 是否把 restore/build 输出重定向到 Unity 扫描范围之外。
- 是否误把 Roslyn 依赖 DLL 复制到了 Unity 项目。

## 7.5 Analyzer DLL 不工作

优先检查：

- `.dll.meta` 是否包含 `RoslynAnalyzer` label。
- `.dll.meta` 是否设置 `validateReferences: 0`。
- DLL 是否位于 `Editor/SourceGenerators/analyzers/dotnet/cs/`，`analyzers/` 里的 `.asmref` 是否存在。
- Unity 是否重新导入了该 DLL。

## 7.6 Unity 反复重编译

优先检查：

- `TerunCodeGenerator` 写入前是否比较内容。
- 内容不变时是否跳过写文件。
- 是否有 `.meta` 或 generated 文件未被忽略导致反复变动。

# 8. 维护规则

## 8.1 生成文件规则

- 不提交 `Assets/Scripts/Generated/` 下的 generated 文件。
- 需要改变生成结果时，修改 attribute 或 generator，并重新构建 analyzer DLL。

## 8.2 Editor 与 Player 一致性规则

- analyzer 的语义模型和 `TerunCodeGenerator` 的反射模型必须一致，否则 manifest 与生成代码不符。
- 新增类型映射时，两个模型都要覆盖。
- 新增错误诊断时，要确认 Editor 和 Player 构建都会报告。

## 8.3 Schemaless 规则

- `SchemaName == ""` 是合法输入。
- Schemaless topic 应走普通 JSON channel。
- 不要把空 schema 传入 schema channel 注册路径。

## 8.4 验证规则

每次改 ISG 或 build preprocess 后，至少验证：

1. Editor Play Mode 能看到 `/debug/*`。
2. IL2CPP build log 中出现 `[TerunBuildPreprocess]`。
3. Player assembly 包含 `IFoxgloveLogSource` 实现，自定义 asmdef 中的类型也有。
4. Foxglove 连接 Player 后能看到 `/debug/*`。
