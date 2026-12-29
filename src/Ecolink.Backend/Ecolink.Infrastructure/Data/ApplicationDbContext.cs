using Ecolink.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Ecolink.Infrastructure.Data;

/// <summary>
/// DbContext trung tâm của EcoLink tích hợp PostgreSQL 16 và PostGIS 3.4.
/// Tự động nạp các Fluent API Configurations và Interceptors.
/// </summary>
public class ApplicationDbContext : DbContext
{
    public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
        : base(options)
    {
    }

    // ==========================================
    // MODULE 1: AUTH & ACCOUNTS (01_auth_account_module.dbml)
    // ==========================================
    public DbSet<User> Users => Set<User>();
    public DbSet<RecyclerProfile> RecyclerProfiles => Set<RecyclerProfile>();
    public DbSet<StaffProfile> StaffProfiles => Set<StaffProfile>();
    public DbSet<RecyclerPrice> RecyclerPrices => Set<RecyclerPrice>();
    public DbSet<HandoverRequest> HandoverRequests => Set<HandoverRequest>();
    public DbSet<HandoverRequestItem> HandoverRequestItems => Set<HandoverRequestItem>();
    public DbSet<HandoverReceipt> HandoverReceipts => Set<HandoverReceipt>();
    public DbSet<BlogPost> BlogPosts => Set<BlogPost>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<StaffPermissionAssignment> StaffPermissionAssignments => Set<StaffPermissionAssignment>();
    public DbSet<PasswordResetToken> PasswordResetTokens => Set<PasswordResetToken>();
    public DbSet<EmailVerificationToken> EmailVerificationTokens => Set<EmailVerificationToken>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    // ==========================================
    // CÁC ENTITIES KHÁC PHỤC VỤ LIÊN KẾT LIÊN PHÂN HỆ
    // ==========================================
    public DbSet<UserEcoProfile> UserEcoProfiles => Set<UserEcoProfile>();
    public DbSet<CollectionPartner> CollectionPartners => Set<CollectionPartner>();
    public DbSet<AcceptedMaterial> AcceptedMaterials => Set<AcceptedMaterial>();
    public DbSet<TradeOrder> TradeOrders => Set<TradeOrder>();
    public DbSet<ChatMessage> ChatMessages => Set<ChatMessage>();
    public DbSet<TransactionReceipt> TransactionReceipts => Set<TransactionReceipt>();
    public DbSet<WasteCategory> WasteCategories => Set<WasteCategory>();
    public DbSet<SortingRule> SortingRules => Set<SortingRule>();
    public DbSet<PlatformPolicySection> PlatformPolicySections => Set<PlatformPolicySection>();
    public DbSet<AIFeedbackLog> AIFeedbackLogs => Set<AIFeedbackLog>();
    public DbSet<UserPointWallet> UserPointWallets => Set<UserPointWallet>();
    public DbSet<PointTransaction> PointTransactions => Set<PointTransaction>();
    public DbSet<DailyCheckinLog> DailyCheckinLogs => Set<DailyCheckinLog>();
    public DbSet<VirtualTreeProgress> VirtualTreeProgresses => Set<VirtualTreeProgress>();
    public DbSet<Gift> Gifts => Set<Gift>();
    public DbSet<GiftRedemption> GiftRedemptions => Set<GiftRedemption>();
    public DbSet<EcoFact> EcoFacts => Set<EcoFact>();
    public DbSet<GamificationConfig> GamificationConfigs => Set<GamificationConfig>();
    public DbSet<PointRateRule> PointRateRules => Set<PointRateRule>();
    public DbSet<TreeLevelThreshold> TreeLevelThresholds => Set<TreeLevelThreshold>();
    public DbSet<LeaderboardCycle> LeaderboardCycles => Set<LeaderboardCycle>();

    // ==========================================
    // MODULE M-15: GOVERNANCE, STAFF & AUDIT TRAIL (FE-17, FE-18)
    // ==========================================
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<AccountModerationLog> AccountModerationLogs => Set<AccountModerationLog>();

    // ==========================================
    // MODULE M-12: IN-SYSTEM SERVICE PACKAGES & VIETQR PAYMENT (FE-14)
    // ==========================================
    public DbSet<ServicePackage> ServicePackages => Set<ServicePackage>();
    public DbSet<ServiceOrder> ServiceOrders => Set<ServiceOrder>();
    public DbSet<UserSubscription> UserSubscriptions => Set<UserSubscription>();
    public DbSet<PaymentWebhookLog> PaymentWebhookLogs => Set<PaymentWebhookLog>();

    // ==========================================
    // MODULE M-13: AI MISCLASSIFICATION FEEDBACK & DATASET CURATION (FE-15)
    // ==========================================
    public DbSet<AiScanHistory> AiScanHistories => Set<AiScanHistory>();
    public DbSet<AiDatasetItem> AiDatasetItems => Set<AiDatasetItem>();
    public DbSet<AiDatasetVersion> AiDatasetVersions => Set<AiDatasetVersion>();
    public DbSet<AiDatasetVersionItem> AiDatasetVersionItems => Set<AiDatasetVersionItem>();

    // ==========================================
    // MODULE M-11: RATING, REVIEW & COMPLAINT RESOLUTION (FE-10)
    // ==========================================
    public DbSet<TransactionReview> TransactionReviews => Set<TransactionReview>();
    public DbSet<TransactionComplaint> TransactionComplaints => Set<TransactionComplaint>();

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        base.OnConfiguring(optionsBuilder);
        optionsBuilder.ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning));
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Kích hoạt PostGIS extension trong PostgreSQL
        modelBuilder.HasPostgresExtension("postgis");

        // Quét tự động tất cả các cấu hình Fluent API trong tầng Infrastructure
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ApplicationDbContext).Assembly);

        modelBuilder.HasSequence<long>("seq_handover_request_code").StartsAt(1).IncrementsBy(1);
        modelBuilder.HasSequence<long>("seq_handover_receipt_code").StartsAt(1).IncrementsBy(1);
    }
}
