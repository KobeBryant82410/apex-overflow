# 双人 Git 协作说明

仓库已经初始化，远端为 <https://github.com/KobeBryant82410/apex-overflow>. 日常只需要记住四步：**先拉、开分支、提交、推送**。

## 第一次配置

共同开发者先安装 Git，然后克隆并设置自己的提交身份：

```powershell
git clone https://github.com/KobeBryant82410/apex-overflow.git
cd apex-overflow
git config user.name "你的名字"
git config user.email "你的 GitHub 邮箱"
git switch main
git pull --ff-only origin main
```

本机原工作目录已经配置好远端，不需要再克隆：

```powershell
cd "D:\Horizons"
git status
git pull --ff-only origin main
```

### 大文件不在 Git 里

`engine/ApexOverflow/assets/`、`release/`、`.godot/`、`logs/`、`.tools/` 和根目录压缩包被 `.gitignore` 排除，这是有意设计：

- Git 共享引擎源码、配置、工具、文档与 `art_sources/` 中的离线资源源文件，适合文本差异与代码评审。
- 约 2.85 GB 的运行时资源库只保存在本地 `release/godot/assets/`，不进入 Git；共同开发者需要从发行包恢复该目录，并在从源码重新导出前临时复制到 `engine/ApexOverflow/assets/`。
- `release/` 是可再生成的本地发行产物，不提交；不要用 `git add -f` 强行加入资产、exe、pck、存档或日志。
- 若以后需要版本化大型二进制资产，应单独评估 Git LFS、GitHub Release 或制品仓库，不要把 GB 级文件直接塞进普通 Git 历史。

## 每天开始前

```powershell
git switch main
git pull --ff-only origin main
git status
```

工作区应当干净，且 `main` 与 `origin/main` 同步后再改代码。不要在有未提交改动时强行切换分支。

## 开发一个功能

一个功能一条分支，名字短而清楚，例如 `feat/reconnect-timer`、`fix/lobby-layout`：

```powershell
git switch -c feat/reconnect-timer
```

修改并验证后，先看清自己改了什么：

```powershell
git status --short
git diff
git diff --check
```

只暂存本次相关文件，再提交并推送：

```powershell
git add engine/ApexOverflow/scripts/NetworkRaceSession.cs
git add docs/archive/AUDIT-2026-12-26.md
git commit -m "feat: add race reconnect window"
git push -u origin feat/reconnect-timer
```

第一次推送使用 `-u`，以后同一分支直接 `git push`。小改动也可以直接在 `main` 上提交：

```powershell
git switch main
git pull --ff-only origin main
git add <相关文件>
git commit -m "docs: clarify build steps"
git push origin main
```

## 查看并拉取对方修改

对方推送功能分支后，先抓取远端引用：

```powershell
git fetch --all --prune
```

查看所有分支和最近提交：

```powershell
git branch -a
git log --oneline --decorate --graph --all -15
```

第一次查看对方的 `feat/reconnect-timer`：

```powershell
git switch --track origin/feat/reconnect-timer
git pull --ff-only
```

以后继续看同一分支只需：

```powershell
git switch feat/reconnect-timer
git pull --ff-only
```

也可以直接在 GitHub 的 Branches / Compare 页面看差异、评论并发起 Pull Request。建议 `main` 只接收已验证的改动，功能开发统一走分支。

## 合并与收尾

功能验证后，在 GitHub 发起 Pull Request 并合并到 `main`。本机同步并删除已合并分支：

```powershell
git switch main
git pull --ff-only origin main
git branch -d feat/reconnect-timer
git push origin --delete feat/reconnect-timer
```

如果两人同时改了同一行，会收到冲突。先运行 `git status` 看冲突文件，手动保留正确内容并删除 `<<<<<<< / ======= / >>>>>>>` 标记，验证后再 `git add`、`git commit`、`git push`。想放弃尚未提交的合并可执行 `git merge --abort`。

## 最常用的检查命令

| 目的 | 命令 |
| --- | --- |
| 当前分支与未提交文件 | `git status --short --branch` |
| 尚未暂存的差异 | `git diff` |
| 已暂存的差异 | `git diff --cached` |
| 最近提交图 | `git log --oneline --decorate --graph --all -15` |
| 某个提交改了什么 | `git show --stat <提交>` |
| 谁改过某一行 | `git blame <文件>` |
| 暂时收起未提交改动 | `git stash push -m "说明"` |
| 恢复最近收起的内容 | `git stash pop` |
| 撤销某文件未提交改动 | `git restore -- <文件>` |

## 三条安全规则

- 不对 `main` 使用 `git push --force`，也不要重写已经推送的共享提交。
- 提交前运行 `git diff --check` 和与改动相关的构建/测试；不要提交 `bin/`、`obj/`、`.godot/`、`release/`。
- 提交前确认 `git status` 和 `git diff --cached` 只有自己这次要共享的文件。
