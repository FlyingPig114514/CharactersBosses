# 交接报告：本地 ACE-Step 部署（2026-12-12）

> **一句话**：给本机装一套能用显卡跑的 AI 音乐生成（ACE-Step 3.5B），用来给模组里的 Boss 做**分段** BGM；目前环境搭了一半，卡在 PyTorch cu128 下载太慢。
>
> 相关工作目录：`D:\Sts2ModProject\Downfall Expansion Vanilla Characters as Bosses`（模组仓库）
> 安装目录：`D:\AI\acestep`（**在工作区之外**，因此必须有 Full access 权限）

---

## 0. 先读这两个文件

| 文件 | 作用 |
|---|---|
| `docs/plans/custom-bgm-segments.md` | **要做什么音频**：原版分段机制、我们怎么切段、素材规格（BPM/长度/响度/无缝循环）、代码落点 |
| 本文件 | **环境怎么搭**：已做到哪、还差什么、所有踩过的坑和可用镜像 |

---

## 1. 现状快照

| 组件 | 状态 | 位置 |
|---|---|---|
| 权限 | ✅ Full access | GUI 设置 → 通用设置 → 权限 |
| uv | ✅ 0.13.14，用 `python -m uv` 调用 | 装在 `D:\Program Files\Python314`（系统 3.14，仅用来跑 uv） |
| Python 3.12.16 | ✅ 独立解释器 + venv | `D:\AI\acestep\.venv` |
| ACE-Step 源码 | ✅ 87 个文件 | `D:\AI\acestep\ACE-Step` |
| 模型权重 **7.71 GB / 12 个文件** | ✅ **全部下完且 sha256 全部校验通过** | `D:\AI\acestep\models\ACE-Step-v1-3.5B` |
| 权重下载脚本 | ✅ 见 §2⑤（断点续传，单流） | `.tmp\acestep-dl-one.ps1` |
| PyTorch cu128 | ✅ **torch 2.9.1+cu128 + torchaudio 2.9.1+cu128 + torchvision 0.24.1+cu128**（走 SJTU 镜像，实测 4.3–50 MB/s） | wheel 留在 `D:\AI\acestep\wheels` |
| ACE-Step 依赖 | ✅ 138 个包 + `-e` 本体 | — |
| 首次测试生成 | ✅ **已跑通**：30 s / 30 步 = 41 s，峰值显存 6.25 GB；120 s / 12 步 = 49 s，峰值 6.32 GB | `D:\AI\acestep\out\` |

**① ② ③ 三步都已完成并验证过**（2026-12-12 19:50）。下一步只剩「定风格 → 批量抽卡」。


---

## 2. 待办（按顺序做）

### ① 装 PyTorch cu128 —— ✅ 已完成

**关键修正：SJTU 镜像的目录结构不是扁平文件列表，而是「每包一个索引页」**，wheel 仍然按扁平文件名放在 `cu128/` 下：

```powershell
# 列某个包有哪些轮子（拿到带 sha256 的准确文件名）
curl.exe -s --ssl-no-revoke "https://mirror.sjtu.edu.cn/pytorch-wheels/cu128/torch/"
# 真正的下载地址（%2B 就是 +）
$base='https://mirror.sjtu.edu.cn/pytorch-wheels/cu128'
curl.exe --ssl-no-revoke -L -C - -o "$dir\torch-2.9.1+cu128-cp312-cp312-win_amd64.whl" "$base/torch-2.9.1%2Bcu128-cp312-cp312-win_amd64.whl"
```

现成脚本：`.tmp\acestep-get-wheels.ps1 [-Only torch|torchaudio|torchvision]`（自带断点续传 + 与远端 content-length 对账）。
实测速度：**2.66 GB 的 torch 用了 54 秒（约 50 MB/s）**，torchaudio 2.1 MB、torchvision 9.2 MB 都是秒级。
三个轮子的 sha256 已与镜像公布的哈希逐一核对通过。

验证（已通过）：

```powershell
D:\AI\acestep\.venv\Scripts\python.exe -c "import torch;print(torch.__version__, torch.cuda.is_available(), torch.cuda.get_device_name(0), torch.cuda.get_device_capability(0), torch.cuda.get_arch_list())"
# 2.9.1+cu128 True NVIDIA GeForce RTX 5060 Laptop GPU (12, 0) [... 'sm_100', 'sm_120']
```

另外实测 bf16 matmul 在 512×512 上正常，`mem_get_info()` 空闲约 7.0 GB（满载 8151 MiB）。

### ② 装 ACE-Step 依赖 —— ✅ 已完成

```powershell
$py='D:\AI\acestep\.venv\Scripts\python.exe'
$env:UV_DEFAULT_INDEX='https://pypi.tuna.tsinghua.edu.cn/simple'
# 只剔 torch / torchaudio 两行，torchvision 必须留着（见下）
python -m uv pip install --python $py -r 'D:\AI\acestep\wheels\req-no-torch.txt'
python -m uv pip install --python $py --no-deps -e D:\AI\acestep\ACE-Step
```

**⚠ 原计划「剔掉 torch/torchaudio/torchvision 三行」是错的：`acestep/music_dcae/music_dcae_pipeline.py:13` 有 `import torchvision.transforms`。**
剔掉之后 `from acestep.pipeline_ace_step import ACEStepPipeline` 直接 `ModuleNotFoundError: No module named 'torchvision'`。
正确做法：torchvision 也走 SJTU 的 cu128 轮子（`torchvision-0.24.1+cu128-cp312-cp312-win_amd64.whl`，9.2 MB），
**绝不能用 PyPI 的**（会拉 CPU 版并把 torch 一起换掉）。

装完核对：`torch 2.9.1+cu128 / torchvision 0.24.1+cu128 / cuda True`，138 个依赖包 + `ace-step==0.2.0`（editable）。

已知无害告警：`peft` 抱怨 `transformers 4.50 < 5.6`（ACE-Step 自己钉的 4.50.0，别升）；
`diffusers` 实际装到 0.39.0（requirements 只要 >=0.33），跑通无碍。

### ③ 跑通一次测试生成 —— ✅ 已完成

脚本：`.tmp\acestep-smoke-test.py`（`--seconds --steps --seed --name`），依赖 `.tmp\acestep_compat.py`（见坑 6）。

```powershell
D:\AI\acestep\.venv\Scripts\python.exe .tmp\acestep-smoke-test.py --seconds 30 --steps 30 --name smoke_test
D:\AI\acestep\.venv\Scripts\python.exe .tmp\acestep-analyze.py D:\AI\acestep\out\smoke_test.wav
```

实测数据（RTX 5060 Laptop 8 GB）：

| 目标长度 | 步数 | 加载 | 生成 | 速度 | **峰值显存** | 产出 |
|---|---|---|---|---|---|---|
| 30 s | 30 | 20 s | 41 s | 0.73× 实时 | **6.25 GB** | 29.91 s / 48 kHz / 2ch |
| 120 s | 12 | 20 s | 49 s | 2.46× 实时 | **6.32 GB** | 119.91 s / 48 kHz / 2ch |

- 30 s 那份：peak −1.08 dBFS、RMS −13.45 dBFS、0 个静音段、0 削波、立体声相关 +0.152。
- 120 s 那份：peak −1.64 dBFS、RMS −15.15 dBFS、0 静音、0 削波。
- **长曲子没问题**：>48 s 自动走 `decode_overlap`（日志会打 `Using Overlapped DCAE and Vocoder`），
  显存基本不涨（6.25 → 6.32 GB），所以 `custom-bgm-segments.md` 要求的 1:30–2:00 可以直接生成。
- 8 GB 是紧的但够用：**跑之前确认没有别的吃显存的程序**（实测空闲 7.0 / 8.15 GB 时能过；
  如果只剩 6.3 GB 会贴边 OOM）。


### ④ 批量抽卡脚本（下一步，等用户定风格）

按 `custom-bgm-segments.md` §3 的规格：按 Boss 分目录、每 Boss 至少 A/B 两段、同 BPM 同调、统一 -14 LUFS、把 BPM/种子写进元数据文件。

已经踩明的实现约束：

- 必须 `import acestep_compat`（坑 6）、`pipe.load_checkpoint(CKPT)`（坑 7）、`HF_HUB_OFFLINE=1`（坑 8）。
- 输出 48 kHz（坑 10）⇒ 抽完统一重采样到 44.1 kHz 再进 PCK。
- 单次生成 120 s 约 50 s（12 步）～2–3 分钟（30–60 步），**串行跑，别并行**（一个进程就吃 6.3 GB 显存）。
- **A/B 两段要同 BPM 同调**：靠同一个 `manual_seeds` 只管住「同一请求可复现」，A/B 之间的一致要靠 prompt 里写死 BPM/调性，且建议 B 段用 A 段的 seed 体系（seed 相近）+ 同样的 BPM 词。
- 每个产物立刻用 `.tmp\acestep-analyze.py` 过一遍（防静音/削波），并把 `prompt / seed / steps / bpm / 时长` 写进同目录 json。


### ⑤ 接进模组

`src/Hooks/Core/BossBgm.cs` + 新段落表 + 按小节对齐的交叉淡化；素材进 `tools\art\audio\custom\<boss>\`，在 `tools\art\pck_extras.txt` 里映射到 `res://CharacterBosses/audio/custom/...`（注意这份文件由 `tools\art\make-extras.ps1` 生成，要同步脚本，否则重生成会被抹掉）。

---

## 3. 环境事实（实测，别再重新试错）

### 网络（2026-12-12 实测）

| 端点 | 结论 |
|---|---|
| `pypi.tuna.tsinghua.edu.cn` | ✅ 1.5 s —— 作 pip/uv 默认源 |
| `hf-mirror.com` | ✅ 2.5 s，权重 **1–2.7 MB/s** —— 下模型只走这里 |
| `registry.npmmirror.com`（python-build-standalone） | ✅ 21 MB 解释器秒级，uv 的 `UV_PYTHON_INSTALL_MIRROR` 指这里 |
| `data.jsdelivr.com` + `fastly.jsdelivr.net` / `gcore.jsdelivr.net` | ✅ 用来拿 GitHub 仓库源码（`cdn.jsdelivr.net` 反而不通） |
| `raw.githubusercontent.com`（单文件） | ✅ 0.7 s |
| `github.com` **git clone** | ❌ 10 分钟只拉下 `.git`，别浪费时间 |
| `download.pytorch.org` | ⚠️ 可连但 **0.12 MB/s**，uv 会反复重下 |
| `mirrors.aliyun.com/pytorch-wheels` | ⚠️ 0.15 MB/s |
| **`mirror.sjtu.edu.cn/pytorch-wheels/cu128`** | ✅✅ **本轮实测 4.3 MB/s（小流量）、50 MB/s（2.66 GB 的 torch）—— torch 就走这个** |
| `gitclone.com` / `kkgithub.com` / `ghfast.top` / `raw.gitmirror.com` | ❌ 502 / 不通 |

### 权重下载的真相（重要）

- hf 的 `resolve` 会 302 到 **`cas-bridge.xethub.hf.co`（Xet 存储）**，单流速度 0.6–2.8 MB/s，**多文件并行能叠加**（4 条并行实测合计 5.7 MB/s，是单流的 10 倍）。
- **但同一个文件切成多段 `Range` 并行会全部卡死**：实测 4 条 `curl -r` 对同一文件跑了 5 分钟，文件 0 字节、每条 CPU 只 0.5 s（等于连上就不动）。所以**大文件别分片，宁可一条流慢慢下**；提速只能靠「不同文件并行」。
- 文件清单与 sha256（可用 `?blobs=true` 的 API 复核）：`ace_step_transformer/diffusion_pytorch_model.safetensors` 6,611,422,728 / `music_dcae_f8c8/...` 313,646,516 / `music_vocoder/...` 206,350,988 / `umt5-base/model.safetensors` 1,127,460,248 / `umt5-base/tokenizer.json` 16,837,459。
  **以本地 `Get-FileHash` 对完这 5 个哈希 = 权重没问题**（本轮 5 个全部 OK）。
- 仓库里一共 15 个文件，其中真正要下的就 12 个（README / .gitattributes 不用）。原文档写「14 个文件」偏了 2 个。


### 模型仓库 id 的真实名字

`ACE-Step/ACE-Step-v1-3.5B` 只是别名，API 返回的真实 id 是 **`ACE-Music/ACE-Step-v1-3.5B`**；下载地址形如
`https://hf-mirror.com/ACE-Music/ACE-Step-v1-3.5B/resolve/main/<文件相对路径>`。
`ACE-Step-v1-3.5B-turbo` / `ACE-Step-1.5` 这些名字 **404，不存在**。

### 硬件

- GPU：**RTX 5060 Laptop，8151 MiB，Blackwell（sm_120）** ⇒ 必须 cu128 wheel。
- 系统 Python 是 **3.14**，torch 没有 3.14 的 cu128 wheel ⇒ 一切依赖装进 `.venv`，别碰系统 python。
- 磁盘：C 84 GB / D 230 GB 空余；权重 + venv + 候选音频 20 GB 内。

---

## 4. 别踩的坑（都是真的踩过）

1. `pip install -e .` / `pip install -r requirements.txt` **直接来** ⇒ 会把 PyPI 的 CPU 版 torch 装上，覆盖 GPU 版。必须先本地装 wheel 再装剔掉 torch 的依赖。
2. 用 `Get-ChildItem` 量下载中文件的体积 ⇒ 常常报 0（缓存）。**注意：用 `(Get-Item $p).Length` 也照样可能读到 0**（本轮 4 个正在下载的文件全报 0，下载完才发现是满的）⇒ 别拿「0 字节」当「下载失败」，看 `curl` 进程在不在、CPU 有没有涨。
3. 在 `workspace-write` 权限下试联网（`curl` / `pip`）⇒ TLS 直接被拦，不是网络问题，是沙箱。必须 Full access。
4. 抽卡时开着游戏 ⇒ 8 GB 显存不够，OOM。
5. 把权重放 C 盘 ⇒ 没必要，D 盘空得多。
6. **`torchaudio 2.9` 的 `save()` 一律走 torchcodec**，`backend="soundfile"` 参数已被忽略 ⇒ 没有 torchcodec（它又要 FFmpeg DLL）就必然在「GPU 算完、只差写文件」那一刻 `ImportError`。
   ACE-Step 的 `save_wav_file()` 正是调 `torchaudio.save()`。解决：`.tmp\acestep_compat.py` 把 `torchaudio.save` 换成 soundfile 实现，**在跑 pipeline 前 `import acestep_compat`**（不改游戏/上游源码）。
7. **`pipe.load_checkpoint()` 不传参数 ≠ 用构造函数的 `checkpoint_dir`**：源码里 `load_checkpoint(checkpoint_dir=None)` 会直接 `snapshot_download()` 去 huggingface 重下 7.7 GB。必须写 `pipe.load_checkpoint(CKPT)`。
8. 本机 python 直连 `huggingface.co` 会 **`CERTIFICATE_VERIFY_FAILED`**（缺中间证书），所以一定加 `HF_HUB_OFFLINE=1` / `TRANSFORMERS_OFFLINE=1`，否则一有网络调用就炸（而且失败前会先尝试下载）。
9. `PYTORCH_CUDA_ALLOC_CONF` 在 torch 2.9 已废弃 ⇒ 用 `PYTORCH_ALLOC_CONF=expandable_segments:True`（8 GB 卡贴边跑，防碎片 OOM）。
10. **ACE-Step 输出是 48 kHz，不是 44.1 kHz**（`latents2audio` 默认 `sample_rate=48000`）。`custom-bgm-segments.md` §3 写的 44.1 kHz 需要在抽卡后自己重采样（`soxr` 已随依赖装好）。

---

## 5. 验证口径（怎样算这活干完了）

- [x] `torch.cuda.is_available() == True` 且设备名是 RTX 5060 Laptop
- [x] `D:\AI\acestep\models\ACE-Step-v1-3.5B` 下 12 个文件齐全、合计 **7.71 GB**、5 个哈希全对
- [x] 能生成一段 ≥30 s 音频，落在 `D:\AI\acestep\out\` 里（30 s 与 120 s 各一份，见 §2③）
- [ ] 抽卡脚本能一次产出某 Boss 的 A/B 两段，且两段 BPM 一致
- [ ] 模组里那场 Boss 战实机切段正常（`mod_log` 有分段日志，听感无爆音）

---

## 6. 时间线（下次知道停在哪）

- 17:44 装 uv、建 3.12 venv（npmmirror）
- 17:45 起 uv 装 torch ⇒ 反复断流（0.12 MB/s），18:20 放弃
- 17:5x–18:0x 用 jsDelivr 抓 ACE-Step 源码（git clone 超时）
- 18:30 起 curl 断点续传下权重（hf-mirror，1–2.7 MB/s）
- 19:1x 权重主模型 4.0 / 6.3 GB，torch 仍缺，权限刚切 Full access
- **19:1x SJTU 镜像拿到 torch/torchaudio（50 MB/s）+ torchvision ⇒ cuda True、sm_120、bf16 matmul OK**
- **19:3x 权重改 4 文件并行（合计 5.7 MB/s），主模型分片失败后回到单流 ⇒ 19:5x 全部下完、5 个 sha256 全对**
- **19:46 依赖 138 包装完 + editable 本体；逐个坑修掉（torchvision / load_checkpoint 参数 / HF offline / torchaudio.save）**
- **19:48 首次测试生成成功**：30 s / 30 步 = 41 s、峰值 6.25 GB
- **19:52 120 s / 12 步 = 49 s、峰值 6.32 GB（长段可行）**

