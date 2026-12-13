namespace SingboxGui.Services;

/// <summary>极简双语支持：调用点直接写中英文，切换语言后重建界面。</summary>
public static class L
{
    public static string Lang { get; set; } = "zh";

    public static bool IsChinese => !string.Equals(Lang, "en", StringComparison.OrdinalIgnoreCase);

    public static string T(string zh, string en) => IsChinese ? zh : en;

    private static readonly Dictionary<string, string> UiMap = new(StringComparer.Ordinal)
    {
        ["确定"] = "OK",
        ["取消"] = "Cancel",
        ["保存"] = "Save",
        ["关闭"] = "Close",
        ["知道了"] = "Got it",
        ["准备中…"] = "Preparing…",
        ["完成"] = "Done",
        ["操作失败"] = "Failed",

        ["添加节点"] = "Add node",
        ["编辑节点"] = "Edit node",
        ["保存节点"] = "Save node",
        ["协议"] = "Protocol",
        ["标签 tag"] = "Tag",
        ["服务器地址"] = "Server",
        ["端口"] = "Port",
        ["密码"] = "Password",
        ["加密方式"] = "Method",
        ["插件"] = "Plugin",
        ["插件参数"] = "Plugin options",
        ["传输安全"] = "Transport security",
        ["跳过证书验证"] = "Skip certificate verification",
        ["加密"] = "Cipher",
        ["拥塞控制"] = "Congestion control",
        ["用户名"] = "Username",
        ["启用 TLS"] = "Enable TLS",
        ["传输方式"] = "Transport",
        ["路径 / service name"] = "Path / service name",
        ["Host 头"] = "Host header",
        ["uTLS 指纹"] = "uTLS fingerprint",
        ["Reality 公钥"] = "Reality public key",
        ["Reality short id"] = "Reality short id",
        ["混淆"] = "Obfuscation",
        ["混淆密码"] = "Obfuscation password",
        ["用户名（可选）"] = "Username (optional)",
        ["密码（可选）"] = "Password (optional)",
        ["例如：香港-01"] = "e.g. Hong Kong-01",
        ["域名或 IP"] = "Hostname or IP",
        ["在路由、组与规则中引用此名称"] = "Referenced by routes, groups and rules",
        ["留空表示不使用"] = "Leave empty to disable",
        ["obfs-local 或 v2ray-plugin"] = "obfs-local or v2ray-plugin",
        ["留空则使用服务器地址"] = "Defaults to the server address",
        ["例如 chrome，留空不启用"] = "e.g. chrome; leave empty to disable",
        ["reality 公钥"] = "Reality public key",
        ["reality short id"] = "Reality short id",

        ["经由（前置节点）"] = "Via (upstream node)",
        ["流量先经由该节点，再由它连接当前节点"] = "Traffic dials through this node first",
        ["无（直连）"] = "None (direct)",
        ["前置节点不能是自己。"] = "The upstream node cannot be itself.",
        ["链路存在循环"] = "Detour loop",
        ["链式代理：点击「节点连节点」快速组建多跳链路（支持跨配置/订阅选节点），或在节点编辑器里选择「经由」；保存后会自动切换到该链路。"] =
            "Chaining: click \"Node chain\" to build a multi-hop chain across profiles/subscriptions, or pick \"Via\" in the node editor.",

        ["添加路由规则"] = "Add route rule",
        ["编辑路由规则"] = "Edit route rule",
        ["匹配类型"] = "Match type",
        ["匹配值"] = "Match value",
        ["出站 outbound"] = "Outbound",
        ["直接拒绝（REJECT）"] = "Reject traffic",
        ["域名后缀 domain_suffix"] = "Domain suffix (domain_suffix)",
        ["完整域名 domain"] = "Exact domain",
        ["域名关键词 domain_keyword"] = "Domain keyword",
        ["域名正则 domain_regex"] = "Domain regex",
        ["IP 段 ip_cidr"] = "IP CIDR",
        ["来源 IP 段 source_ip_cidr"] = "Source IP CIDR",
        ["目标端口 port"] = "Destination port",
        ["来源端口 source_port"] = "Source port",
        ["进程名 process_name"] = "Process name",
        ["规则集 rule_set"] = "Rule set",
        ["多个值用英文逗号分隔，例如 google.com, github.com"] = "Separate multiple values with commas, e.g. google.com, github.com",

        ["下载最新版"] = "Download latest",
        ["检查更新"] = "Check for updates",
        ["浏览"] = "Browse",
        ["自动"] = "Auto",
        ["协议嗅探"] = "Sniff",
        ["DNS 劫持"] = "Hijack DNS",
        ["拒绝连接"] = "Reject",
        ["逻辑规则"] = "Logical rule",
        ["路由"] = "Route",

        ["请填写标签。"] = "Please enter a tag.",
        ["请填写服务器地址。"] = "Please enter a server address.",
        ["端口无效。"] = "Invalid port.",
        ["标签已存在，请换一个。"] = "This tag already exists.",
        ["标签不能使用保留名称。"] = "This tag is reserved.",
        ["请填写密码。"] = "Please enter a password.",
        ["请填写 UUID。"] = "Please enter a UUID.",
        ["请填写匹配值。"] = "Please enter a match value."
    };

    /// <summary>用于 Ui 构建器的兜底翻译：只翻译已知的静态界面文案，用户数据原样返回。</summary>
    public static string Tr(string zh)
        => IsChinese ? zh : UiMap.TryGetValue(zh, out var en) ? en : zh;
}
