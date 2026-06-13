CuttingBoardController 使用说明（Chopping System）
📌 系统概述

CuttingBoardController 是切菜系统的核心脚本，负责实现以下功能：

检测食材进入菜板范围
将食材吸附到菜板指定位置
检测玩家是否在交互范围内
处理玩家输入（按住 F 切菜）
根据配方生成切好的食物
跟踪切好的物体是否被拿走，并重置状态

该系统基于 Tag + Recipe Database 映射 工作。

⚙️ 工作流程（核心逻辑）

整个切菜流程如下：

食材进入检测范围（ingredientDetectPoint）
系统识别食材 Tag，并匹配配方
食材被吸附到菜板（placedIngredientPoint）
玩家进入范围（playerDetectPoint）
玩家按住 F 键开始切菜
达到指定时间后执行切菜：
删除原食材
生成切好的 prefab
对齐位置
新物体被 BoardOutputItem 跟踪
当物体离开菜板 → 重置状态
🧩 关键依赖组件
1. CuttingBoardRecipeDatabase

用于定义：

Ingredient Tag → Output Prefab

例如：

Tomato → Tomato pieces
2. IngredientToProductMap

数据结构，用于在 Inspector 中配置映射。

3. BoardOutputItem

挂在生成物体上，用于检测：

👉 “切好的物体是否离开菜板”

4. BoundsUtility

用于计算物体 Bounds，实现：

精准对齐
避免 pivot 偏移问题
🧪 Inspector 参数说明
Detection（食材检测）
参数	作用
Ingredient Detect Point	食材检测中心
Ingredient Detect Radius	检测范围
Ingredient Layer	食材 Layer
Player Detection（玩家检测）
参数	作用
Player Detect Point	玩家检测中心
Player Detect Radius	检测范围
Player Layer	玩家 Layer
Placement（放置）
参数	作用
Placed Ingredient Point	食材吸附位置
Output（生成）
参数	作用
Output Spawn Point	输出生成参考点
Output Spawn Height Offset	高度微调
Chop Settings（切菜设置）
参数	作用
Chop Duration	切菜时间（秒）
Chop Key	按键（默认 F）
Recipe
参数	作用
Recipe Database	配方数据库引用
🔧 使用步骤（如何添加新食材）
创建食材 Prefab
设置 Tag（必须与配方一致）
设置 Layer（必须在 Ingredient Layer 内）
添加 Collider（必须）
（可选）添加 Rigidbody
在 CuttingBoardRecipeDatabase 中添加映射：
Tag → Output Prefab
⚠️ 常见问题
❗ 无法检测食材

检查：

是否有 Collider
Layer 是否匹配
是否在检测范围内
❗ 按 F 没反应

检查：

玩家是否在范围内
Player Layer 是否匹配
是否持续按住 F
❗ 无法生成切菜结果

检查：

Tag 是否匹配
配方是否存在
Output Prefab 是否设置
❗ 物体生成位置不对

原因：

pivot 偏移
prefab 不规范

系统已通过 Bounds 做对齐，但仍建议模型中心合理

🧠 Gizmos（调试辅助）

在 Scene 视图中选中菜板可以看到：

黄色球：食材检测范围
青色球：玩家检测范围
紫色点：食材放置点
绿色点：输出生成点

👉 用于调试交互范围

🚧 后续扩展（多人方向）

该系统后续可扩展为多人版本：

输入由客户端触发
切菜逻辑由服务器执行
输出物体使用 NetworkObject 同步
状态（正在切 / 完成）需要同步