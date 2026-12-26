VANTOM   /   主场优势
五位角色的 Boss 房间背景

先完整解压。双击 START.html，点击角色切换背景，点击「播放入场与驻场」观看动态效果。
也可以按 1–5 或左右方向键切换。预览不需要安装游戏、Vantom 或 Godot，可离线使用。

    01    铁甲战士        焚营烟火        Ironclad        burn
    02    静默猎手        月下骨庭        Silent          silent
    03    储君            星空王庭        Regent          stars
    04    故障机器人      数据空间        Defect          data
    05    亡灵契约师      魔典之中        Necrobinder     grimoire

查看素材
    Stills     五张 1920 × 1080 PNG，已由 Godot 合成，可直接作为静态背景。
    Motion     五段 1280 × 720、24 fps 无声 MP4，从深色底演示入场及驻场。
    Godot      动态背景工程，含分层美术、材质、脚本与切换示例。
    视频是演示片段。需要持续播放的环境动画时，请使用工程里的实时效果。

运行示例
    在 Godot 4.5.1 中导入 Godot/project.godot，等待资源导入完成后按 F5。
    数字 1–5 或 ← → 切换房间，R 重播入场，空格退场，F 切换全屏，Esc 退出。
    默认直接显示完整背景。示例使用纯色底和固定入场位置，不需要战斗角色或 UI。

接入已有项目
    将 Godot/VantomBossRooms 整个目录复制到目标工程的 res:// 下，保留文件名与目录结构。
    Gallery.gd 是最小示例。将背景节点作为战场图层的子节点，放在人物和 UI 后面。
    下例在已经进入场景树的 Node2D 中使用。room_bg 是用于转场的原背景 Control，
    父节点应为 CanvasItem。没有旧房间时，传入与视口同尺寸的深色 ColorRect 即可。

    var field = preload("res://VantomBossRooms/domain_background.gd").new()
    add_child(field)
    field.open_domain(room_bg, null, "silent", true)

    第三个参数用上表末列的字符串。第四个参数 true 为直接驻场，false 为播放入场。
    切换前调用 field.dispose_domain() 恢复原背景，再打开下一个房间。
    播放退出动画用 field.close_domain()。中途卸载时先调用 field.dispose_domain()。
    传入 null 可独立演示。若接入战斗人物或血条，请自行核对节点层级与转场逻辑。
    主控会暂时重挂原背景节点。开发时请传入专用的背景层，避免连带角色和界面。
    亡灵契约师转场会尝试淡化相对路径 ../../AllyContainer 和 ../../EnemyContainer。
    储君转场可读取敌方节点。若只需 Boss 房常驻背景，建议使用 true。

导出提示
    动态路径加载的资源也要纳入导出。建议保留 VantomBossRooms 全部文件。
    故障机器人使用 defect_eyes.png、defect_water_detail.png 和 defect_numbers.ttf。
    此副本优先读取原始文件，缺失时尝试导入资源。打包后请检查双蓝光、水面与数字。
    字体为 Kreon Bold，随附原许可 VantomBossRooms/Kreon-OFL.txt。

范围
    整理自 Vantom「主场优势」0.115.0 Beta 工程。图片和着色器保留原版内容。
    此分享版重设了资源路径，精简了角色分支，增加了直接驻场入口和独立演示场景。
    仅含背景与相关视觉效果，不含战斗玩法、人物、音乐、游戏程序集或完整模组。
    请作为素材工程使用，无需放入游戏的 mods 目录。目标模组的实际接入尚未测试。
