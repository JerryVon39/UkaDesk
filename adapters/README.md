# UkaDesk · Agent 提醒适配器

适用于 Windows 11 x64 和包含 Agent 接收器的 UkaDesk 便携版 v0.94.0 或更高兼容版本。只想使用桌宠、追番或便条时可以跳过本目录。解压和启动 UkaDesk 都不会自动改动其他应用。

## 首次使用向导

1. 完整解压 Windows 便携包，选择当前账户可写、长期保留的本机目录。启动 UkaDesk，右键立绘或托盘 → **Agent → 接入管理**。向导只检测，不会自行写入接入配置。
2. 选择所需来源，点「一键配置」。检查目标文件和命令，点「确认配置」后才会登记。已有有效接入会沿用旧路径，不必重新安装。
3. Codex 用户在原客户端核对并审阅 6 项 Hooks，点「重新检测」。若只需异步提问，可直接使用 Agent 动态的异步监听。客户端需在本地写入支持的结构化问题和答复记录。监听读取新增事件并在内存匹配编号，不保存对话内容，可随时关闭。
4. DeepSeek Harness 用户先正常启动一次桌面版，完全退出后配置，再重新启动。向导支持 0.3.0-rc.3，未验证的版本不会自动写入。
5. 「测试气泡」只验证角色显示。实际提醒默认要求客户端在后台、等待至少 10 秒，正常回复默认要求回合满 1 分钟。立绘隐藏时只记录。

每次变更前自动备份。「查看详情」可查看本机路径。「移除」撤销对应接入，「恢复备份」可撤销最近一次变更。若备份后有其他修改会停止恢复。准备移动便携目录时，先移除指向该目录的接入。

## 命令行方式（可选）

仅在需要自定义安装位置或恢复更早的备份时使用。请在便携版根目录下运行。以下操作使用随包 Node，写入时需键入相应的英文确认短语。

## 只接入 Codex

~~~powershell
.\runtime\node.exe .\adapters\Manage.mjs codex status
.\runtime\node.exe .\adapters\Manage.mjs codex preview
.\runtime\node.exe .\adapters\Manage.mjs codex install
~~~

检查目标文件和命令中的绝对路径，再输入 install codex。默认使用 CODEX_HOME 指定的用户目录，未设置时使用个人目录下的 .codex。自选目录时，在每次命令末尾加上 --codex-home 'D:\我的设置\Codex 用户'，使用实际的完整路径。支持中文、空格和括号，请避免引号等命令特殊字符。

安装器仅在这个目录管理 hooks.json 里的六项 UkaDesk 命令和 ukadesk 子目录中的转发器与备份。它保留已有钩子和 notify，不编辑 config.toml，不写入信任记录。登记成功后，在支持命令钩子的 Codex 设置中打开 Hooks，或在支持该入口的 CLI 使用 /hooks。逐项核对本机 PowerShell、便携版 runtime\node.exe 和个人目录下的 ukadesk\codex-…mjs 路径及内容，仅信任你认可的条目。移动或升级便携包后，请从新目录重新安装并重新核对信任。旧会话可能需要重新打开。

| 事件 | 含义 |
| --- | --- |
| UserPromptSubmit、Stop、Interrupt | 本轮开始、已有回复、被中断。其他处理器可能让任务继续，回复提示不代表所有工作已验收 |
| PreToolUse、PostToolUse | 仅匹配 request_user_input。同步提问与工具返回可用于判断等待和恢复，异步提问由桌宠单独监听，不依赖此匹配器 |
| PermissionRequest | 记录曾发起权限请求。自动审核可能直接处理，单凭此事件不提示人工审批 |

是否触发取决于本机客户端的钩子支持、信任和配置目录。独立 CLI、编辑器、云端和不同配置下的会话需要分别核实。已有原生通知照常工作，重复时可将 UkaDesk 的这个来源选为「仅记录」。

## 只接入 DeepSeek Harness Desktop

仅验证 Windows 桌面版 0.3.0-rc.3。运行安装或移除命令前，保存工作并完全退出桌面应用。工具检查版本并用它自带的解析器读取插件补丁。版本不匹配时停止，不强行更改配置。请在升级 DeepSeek Harness 前先移除此版插件，确认新版本兼容后再装。

~~~powershell
.\runtime\node.exe .\adapters\Manage.mjs dsh status
.\runtime\node.exe .\adapters\Manage.mjs dsh preview
.\runtime\node.exe .\adapters\Manage.mjs dsh install
~~~

核对目标后输入 install dsh，重新启动桌面版。工具使用 DSH_HOME，未设置时使用个人目录下的 .dsh。它只在 profiles\desktop 内修改 cordis.patch.yml，并管理 ukadesk-agent-events 子目录下的插件和备份。若要更换目录，每次在命令末尾加上 --dsh-home 'D:\我的配置\.dsh' 或 --harness-root 'D:\应用\DeepSeek Harness'。前者指配置根，后者指包含 DeepSeek Harness.exe 的目录。独立 dsh CLI 不使用这个桌面插件。

## 判断是否生效

status 仅核对配置。UkaDesk 的预览提示只验证本机界面。dsh 正常加载后会每 45 秒发送在线信号，Codex 在发生受支持的事件时才发送。可临时选「前后台都提醒」，取消短任务过滤，关闭动态窗口后开始一次正常对话，再查看最近信号。测试后恢复偏好。若没有横幅，请检查专注、安静、全屏、当前来源的提醒方式与 Codex 的信任状态。

## 移除与回退

先处理要移除的来源，然后再删除或移动便携目录。移除只撤销对应的 UkaDesk 登记。停用接收不会移除客户端里的登记。

~~~powershell
.\runtime\node.exe .\adapters\Manage.mjs codex remove
.\runtime\node.exe .\adapters\Manage.mjs dsh remove
~~~

要恢复某次写入前的配置，请使用该操作输出的备份编号。status 也会显示最近编号。将下面的占位文字替换为真实编号，只运行需要的一行。回退后需重新检查客户端登记和信任状态。

~~~powershell
.\runtime\node.exe .\adapters\Manage.mjs codex rollback '备份编号'
.\runtime\node.exe .\adapters\Manage.mjs dsh rollback '备份编号'
~~~

回退会核对备份和当前文件。之后有其他编辑时，先自行备份，使用 remove 保留新配置。若本人修改过 UkaDesk 的条目、配置格式不受支持，或客户端版本不匹配，请保留原文件并手动比对。Codex 备份在个人配置目录的 ukadesk\adapter-backups，dsh 备份在 profiles\desktop\ukadesk-agent-events\backups。备份可能包含其他钩子或插件的私人配置，移除后仍会保留，请勿分享或打包。

## 本机数据范围

Codex 会把标准钩子输入交给本地转发器，输入可能含对话、工具参数和路径。脚本只提取事件所需字段，dsh 插件只观察宿主事件及待处理请求的类型。两端通过同一 Windows 用户的本机管道传递版本、来源、散列或随机标识、状态和时间，不记录或传递正文，不自动审批，也不会将状态发送到外部服务。标识仍可关联同一轮的状态。同账户下的其他进程也可能模拟提示，请回原应用核对。离线期间的事件可能丢失。
