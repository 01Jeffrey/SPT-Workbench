using System;

namespace SPT_AKI_Profile_Editor.Core
{
    public sealed class PendingMailItem
    {
        public string TemplateId { get; init; }
        public string ItemName { get; init; }
        public int Count { get; init; }
        public bool FoundInRaid { get; init; }
        public string SenderId { get; init; } = SystemSenderId;
        public string SenderName { get; init; } = "系统消息 (System)";
        public int DialogueType { get; init; } = 7;
        public string MessageText { get; init; } = "由 SPT 综合修改器发送的补给物品，请点击下方按钮领取。";
        public int StorageDays { get; init; } = 7;

        public const string SystemSenderId = "59e7125688a45068a6249071";

        public string Summary => $"{ItemName} × {Count}" + (FoundInRaid ? " [带勾]" : "");
        public string CreatedDisplay { get; } = DateTime.Now.ToString("HH:mm:ss");
    }
}
