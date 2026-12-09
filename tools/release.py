#!/usr/bin/env python
# -*- coding: utf-8 -*-
"""
一键发布：把安装包同时上传到 GitHub Release 和 Gitee Release。

用法：
    python tools/release.py <github_token> <gitee_token>

流程：
    1. 从 csproj 读版本号
    2. 检查 dist/ 里有没有对应的安装包
    3. 创建 GitHub Release（如果已存在则跳过）+ 上传附件
    4. 创建 Gitee Release（如果已存在则跳过）+ 上传附件

注意：
    · Token 只从命令行参数读，不写进任何文件
    · 已存在的 Release 不会重复创建，只补传缺的附件
"""

import json
import os
import re
import sys
import urllib.error
import urllib.parse
import urllib.request

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))

GITHUB_OWNER = "BOlantha"
GITHUB_REPO = "LiveHelper"
GITEE_OWNER = "BOlantha"
GITEE_REPO = "livehelper"

GH_API = "https://api.github.com"
GITEE_API = "https://gitee.com/api/v5"


# ── 工具函数 ────────────────────────────────

def read_version():
    """从 LiveHelper.csproj 读版本号"""
    csproj = os.path.join(ROOT, "src", "LiveHelper", "LiveHelper.csproj")
    try:
        txt = open(csproj, encoding="utf-8").read()
    except Exception as e:
        print(f"读不到 csproj: {e}")
        return None

    m = re.search(r"<Version>\s*([^<]+?)\s*</Version>", txt)
    return m.group(1) if m else None


def find_installer(version):
    """找安装包，返回绝对路径或 None"""
    name = f"LiveHelper-{version}-setup.exe"
    path = os.path.join(ROOT, "dist", name)
    return path if os.path.exists(path) else None


def http_json(method, url, headers=None, data=None, timeout=300):
    """发请求，返回 (成功, 结果)"""
    req = urllib.request.Request(url, method=method)
    for k, v in (headers or {}).items():
        req.add_header(k, v)
    if data is not None:
        req.data = data

    try:
        with urllib.request.urlopen(req, timeout=timeout) as r:
            body = r.read().decode("utf-8", errors="replace")
            if not body.strip():
                return True, {}
            return True, json.loads(body)
    except urllib.error.HTTPError as e:
        err = e.read().decode("utf-8", errors="replace")
        return False, f"HTTP {e.code}: {err[:400]}"
    except Exception as e:
        return False, str(e)


# ── GitHub ─────────────────────────────────

def gh_request(method, path, token, payload=None):
    headers = {
        "Authorization": f"Bearer {token}",
        "Accept": "application/vnd.github+json",
        "X-GitHub-Api-Version": "2022-11-28",
    }
    data = None
    if payload is not None:
        headers["Content-Type"] = "application/json"
        data = json.dumps(payload).encode("utf-8")

    return http_json(method, f"{GH_API}{path}", headers, data)


def gh_find_release(token, tag):
    ok, res = gh_request("GET", f"/repos/{GITHUB_OWNER}/{GITHUB_REPO}/releases/tags/{tag}", token)
    if ok and isinstance(res, dict) and res.get("id"):
        return res
    return None


def gh_create_release(token, tag, body, name):
    ok, res = gh_request("POST", f"/repos/{GITHUB_OWNER}/{GITHUB_REPO}/releases", token, {
        "tag_name": tag,
        "target_commitish": "main",
        "name": name,
        "body": body,
        "draft": False,
        "prerelease": False,
    })
    return res if ok else None


def gh_upload_asset(token, upload_url, filepath):
    name = os.path.basename(filepath)
    with open(filepath, "rb") as f:
        data = f.read()

    headers = {
        "Authorization": f"Bearer {token}",
        "Content-Type": "application/octet-stream",
    }
    # upload_url 形如 https://uploads.github.com/.../assets{?name,label}
    url = upload_url.split("{")[0] + f"?name={urllib.parse.quote(name)}"
    return http_json("POST", url, headers, data)


# ── Gitee ──────────────────────────────────

def gitee_request(method, path, token, payload=None, raw=None, content_type=None):
    if raw is not None:
        url = f"{GITEE_API}{path}"
        headers = {"Content-Type": content_type} if content_type else {}
        return http_json(method, url, headers, raw)

    data = urllib.parse.urlencode(payload or {}).encode("utf-8")
    headers = {"Content-Type": "application/x-www-form-urlencoded"}
    url = f"{GITEE_API}{path}"
    return http_json(method, url, headers, data)


def gitee_find_release(token, tag):
    ok, res = gitee_request(
        "GET", f"/repos/{GITEE_OWNER}/{GITEE_REPO}/releases/tags/{tag}".replace("/tags/", "/tags/"),
        token)
    # Gitee 的 by-tag 接口不稳定，改用列表查找
    ok, res = gitee_request("GET", f"/repos/{GITEE_OWNER}/{GITEE_REPO}/releases?access_token={token}&per_page=50", None)
    if ok and isinstance(res, list):
        for r in res:
            if r.get("tag_name") == tag:
                return r
    return None


def gitee_create_release(token, tag, body, name):
    ok, res = gitee_request("POST", f"/repos/{GITEE_OWNER}/{GITEE_REPO}/releases", token, {
        "access_token": token,
        "tag_name": tag,
        "target_commitish": "main",
        "name": name,
        "body": body,
        "prerelease": False,
    })
    return res if ok and isinstance(res, dict) else None


def gitee_upload_asset(token, release_id, filepath):
    name = os.path.basename(filepath)
    boundary = "----GiteeBoundary" + os.urandom(8).hex()

    parts = []
    parts.append(f"--{boundary}".encode())
    parts.append(b'Content-Disposition: form-data; name="access_token"')
    parts.append(b"")
    parts.append(token.encode())

    parts.append(f"--{boundary}".encode())
    parts.append(f'Content-Disposition: form-data; name="file"; filename="{name}"'.encode())
    parts.append(b"Content-Type: application/octet-stream")
    parts.append(b"")
    with open(filepath, "rb") as f:
        parts.append(f.read())

    parts.append(f"--{boundary}--".encode())
    parts.append(b"")
    payload = b"\r\n".join(parts)

    return gitee_request("POST",
                         f"/repos/{GITEE_OWNER}/{GITEE_REPO}/releases/{release_id}/attach_files",
                         token, raw=payload,
                         content_type=f"multipart/form-data; boundary={boundary}")


# ── 主流程 ─────────────────────────────────

def main():
    if len(sys.argv) < 3:
        print("用法: python tools/release.py <github_token> <gitee_token>")
        print("")
        print("  github_token: ghp_ 开头（classic token，需要 repo 权限）")
        print("  gitee_token:  在 Gitee 生成的私人令牌（需要 projects 权限）")
        sys.exit(1)

    gh_token = sys.argv[1]
    gitee_token = sys.argv[2]

    version = read_version()
    if not version:
        print("读不到版本号")
        sys.exit(1)

    tag = f"v{version}"
    print("=" * 50)
    print(f"  LiveHelper {version}  发布")
    print("=" * 50)
    print()

    installer = find_installer(version)
    if not installer:
        print(f"找不到安装包: dist/LiveHelper-{version}-setup.exe")
        print("请先运行 tools\\publish.bat 打包")
        sys.exit(1)

    mb = round(os.path.getsize(installer) / 1024 / 1024, 1)
    print(f"安装包: {os.path.basename(installer)}  {mb} MB")
    print()

    body = build_release_body(version)

    # ── GitHub ──
    print("[1/2] GitHub")
    rel = gh_find_release(gh_token, tag)
    if rel:
        print(f"  Release 已存在，跳过创建")
    else:
        rel = gh_create_release(gh_token, tag, body, f"LiveHelper {tag}")
        if not rel:
            print("  创建失败")
        else:
            print(f"  创建成功: {rel.get('html_url')}")

    if rel:
        # 检查附件是否已存在
        existing = [a.get("name") for a in rel.get("assets", [])]
        fname = os.path.basename(installer)
        if fname in existing:
            print(f"  附件已存在，跳过上传")
        else:
            ok, res = gh_upload_asset(gh_token, rel.get("upload_url", ""), installer)
            print(f"  上传: {'成功' if ok else '失败'}")
            if not ok:
                print(f"    {res}")
        print(f"  {rel.get('html_url')}")
    print()

    # ── Gitee ──
    print("[2/2] Gitee")
    rel2 = gitee_find_release(gitee_token, tag)
    if rel2:
        print(f"  Release 已存在，跳过创建")
    else:
        rel2 = gitee_create_release(gitee_token, tag, body, f"LiveHelper {tag}")
        if not rel2:
            print("  创建失败")
        else:
            print(f"  创建成功: id={rel2.get('id')}")

    if rel2:
        rid = rel2.get("id")
        existing2 = [a.get("name") for a in rel2.get("assets", [])]
        fname = os.path.basename(installer)
        if fname in existing2:
            print(f"  附件已存在，跳过上传")
        else:
            ok, res = gitee_upload_asset(gitee_token, rid, installer)
            print(f"  上传: {'成功' if ok else '失败'}")
            if not ok:
                print(f"    {str(res)[:300]}")
        print(f"  https://gitee.com/{GITEE_OWNER}/{GITEE_REPO}/releases/tag/{tag}")

    print()
    print("=" * 50)
    print("  完成")
    print("=" * 50)


def build_release_body(version):
    return f"""LiveHelper {version}

## 这是什么

自己可控的 B 站直播助手 —— 拿推流码、看弹幕、管观众。

**它自己不推流**，推流始终是 OBS 在做，本程序只负责「指挥」。

## 主要功能

- **一键开播** —— 申请推流码 → 写进 OBS → 开始推流，一步完成
- **自动配置 OBS** —— WebSocket 没开会自动帮忙打开
- **弹幕** —— 实时接收弹幕/礼物/舰长/醒目留言，可过滤、搜索、导出
- **在线观众** —— 高能榜排名，含粉丝牌、等级、贡献值、头像
- **房管** —— 右键弹幕可删除、禁言、解除禁言
- **超管警告 / 封禁通知** —— 系统通知 + 提示音，被封禁时自动停推流
- **5 个插件** —— 在线观众面板、直播互动、弹幕朗读、关键词提醒、开播统计

## 安装

下载 `LiveHelper-{version}-setup.exe`，双击运行。

安装包已内置 .NET 8 桌面运行时，不用自己装。

系统要求：Windows 10 / 11 (64 位)

## 重要提醒

本程序使用 B 站的未授权私有接口，可能带来账号和直播风险。

- 仅供个人自用，永久免费开源
- 可能违反 B 站用户协议
- 作者不对账号封禁、直播事故、数据丢失承担责任

首次启动会显示完整免责声明，必须同意才能使用。
"""


if __name__ == "__main__":
    main()
