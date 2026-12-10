# EcoLink Screen Descriptions

> **Related Diagram:** [`ecolink_screen_flow.xml`](./ecolink_screen_flow.xml) (Draw.io multi-tab diagram synced with [`ecolink-web/src/App.tsx`](../../../../ecolink-web/src/App.tsx))

| # | Screen Name | Feature | Description |
| :---: | :--- | :--- | :--- |
| 1 | Sign In | Authentication | Allows any user to authenticate via email/password or Google OAuth (through the compact auth popup or `/login`) and reach their role-specific workspace in the system |
| 2 | User Register | Authentication | Allows a new User to create an account (`/register`), initialize their EcoProfile, and receive authenticated session credentials |
| 3 | Forgot / Reset Password | Authentication | Enables registered accounts to request password recovery and set a new password securely via token verification (`/reset-password`) |
| 4 | Sign Out Confirmation | Authentication | Displays an in-app confirmation modal (`ConfirmLogoutDialog`) before clearing session tokens and redirecting the user back to the Home page (`/logout`) |
| 5 | Home | Public Portal | Serves as the entry page of EcoLink (`/`), introducing the platform, AI scanning highlights, and guiding visitors to public and role-based features |
| 6 | AI Waste Scanner | AI Classification | Allows Visitors and Users to capture or upload waste images (`<= 10 MB`), run Unified YOLO26 Two-Stage inference, view OOD confidence (`60%` threshold), and unlock extra daily scans via sponsored Eco-Ads (`/scanner`) |
| 7 | Waste Sorting Guidance | Public Portal | Displays detailed sorting steps, safety warnings (especially for hazardous/non-recyclable categories), and color-coded bin instructions synchronized with the Admin Rule Engine (`/guidance`) |
| 8 | Waste Catalog & Search | Public Portal | Lists all active waste categories (`IsRecyclable` commercial vs policy-only categories) with descriptions, visual cues, and preparation rules (`/waste`) |
| 9 | Recycler Map & Directory | Location Discovery | Shows verified individual and facility Recyclers on an interactive Leaflet map with radius filters, buying price catalogs, ratings, and facility details before signing in (`/map`) |
| 10 | Blog & Article Detail | Content | Displays recycling knowledge and circular-economy articles published by EcoLink, awarding reading-progress Eco Points for signed-in Users (`/blog`, `/blog/:slug`) |
| 11 | Rewards Store | Gamification | Displays redeemable gifts and partner vouchers alongside Eco Point requirements, enabling atomic redemption for signed-in Users (`/rewards`) |
| 12 | Green Leaderboard | Gamification | Presents community rankings based on Green Points and recycled volume under the configured ranking rules (`/leaderboard`) |
| 13 | EcoFacts Collection | Content & Gamification | Showcases environmental knowledge cards unlocked through Virtual Tree milestones and educational exploration (`/ecofacts`) |
| 14 | Terms & Privacy Policy | Public Portal | Presents EcoLink platform terms of service, trading policies, and user responsibilities (`/terms`) |
| 15 | Profile Management | Account | Lets signed-in users (`User`, `Recycler`, `Staff`, `Admin`) view and update their personal information and avatar (`/account/profile`, `/staff/account`, `/admin/account`) |
| 16 | Change Password | Account | Allows authenticated users across all roles to verify their current password and update it safely (`/account/password`, `/staff/account/password`, `/admin/account/password`) |
| 17 | Notifications Center | Notifications | Collects in-app alerts for handover requests, chat updates, KYB approvals, receipts, complaints, and rewards with direct target navigation (`/account/notifications`, `/recycler/notifications`, `/staff/notifications`, `/admin/notifications`) |
| 18 | AI Misclassification Feedback | AI Feedback & Support | Enables Users to report incorrect AI predictions and submit suggested labels or general platform feedback (`/feedback`) |
| 19 | Recycler Registration (KYB Onboarding) | Onboarding | Provides the two-tier KYB onboarding form (Individual collector with ID card vs Recycling Facility with business license and 5 facility photos) and submission status for Staff review (`/join-recycler`) |
| 20 | Negotiation Chat & Handover Request | Negotiation & Trading | Provides real-time partner chat rooms (`SignalR`) supporting multiple handover orders per conversation, price negotiation, and handover appointment scheduling (`/chat`, `/user/handover`) |
| 21 | My Handover Transactions | Handover Management | Displays active and completed handover orders and supports complaints before a receipt, before receipt confirmation, or within 7 days after completion; reviews remain available for completed orders (`/user/transactions`, `/feedback`) |
| 22 | User Receipt Confirmation | Handover Completion | Displays item-by-item weighed details and proof photos created by the Recycler, requiring an explicit confirmation popup before finalizing the transaction (`/user/receipt`) |
| 23 | Green Points, Virtual Tree & Eco-Ads | Gamification | Lets Users track Green Point history, complete daily check-ins, watch sponsored Eco-Ads, water/fertilize/harvest their Virtual Tree, and view redeemed vouchers (`/user/gamification`) |
| 24 | User VIP Subscription | Service Packages | Enables Users to purchase VIP ad-free / unlimited AI scan packages via VietQR / PayOS and inspect active subscription status (`/user/payout`, `/user/subscription`) |
| 25 | Recycler Dashboard | Recycler Portal | Summarizes incoming handover requests, completed weights, recent ratings, and subscription status for approved Recyclers (`/recycler`) |
| 26 | Incoming Handover Requests | Handover Management | Allows Recyclers to inspect requests, accept or decline appointments, open complaints for accepted/scheduled, receipt-awaiting-confirmation, and completed orders, and jump into negotiation chat (`/recycler/requests`) |
| 27 | Create Handover Receipt | Handover Completion | Lets Recyclers input actual weighed quantities, negotiated unit prices, and scale proof photos to issue an electronic handover receipt (`/recycler/receipt`) |
| 28 | Accepted Waste Catalog & Buying Prices | Recycler Pricing | Allows Recyclers to configure which recyclable categories they purchase along with public per-kg price ranges (`/recycler/catalog`) |
| 29 | Facility Profile & Availability | Recycler Profile | Lets Recyclers update their depot description, operating schedule/availability, GPS coordinates, and 5 facility photos (`/recycler/facility`) |
| 30 | Customer Reviews & Dispute Tracking | Reviews & Complaints | Displays star ratings (`1–5★`) and customer reviews received by the Recycler alongside any open bilateral transaction complaints (`/recycler/reviews`) |
| 31 | Recycler Service Packages | Service Packages | Displays VIP and PRO Verified Badge (`Tích xanh`) tiers, evaluates 4 strict PRO eligibility gates (`KYB`, `WarningCount <= 5`, `>= 50` reviews, `>= 4.0★`), and opens VietQR checkout (`/recycler/packages`) |
| 32 | Staff Operations Dashboard | Staff Portal | Provides Staff operators with live queues for pending AI reviews, KYB applications, complaints, and moderation tasks (`/staff`) |
| 33 | AI Classification Review & Labeling | AI Curation | Enables Staff with `[REVIEW_AI]` permission to inspect low-confidence (`OOD`) or user-reported scan images, correct 10-class labels, and draw YOLO bounding boxes `[0, 1]` (`/staff/ai-review`) |
| 34 | Dataset Packaging & Versioning | AI Curation | Allows Staff with `[CURATE_DATASET]` permission to bundle verified samples using Sticky Stratified Split (`70/20/10`), verify zero SHA-256 leakage, and export training datasets (`/staff/dataset`) |
| 35 | Recycler KYB Application Review | Onboarding Moderation | Lets Staff review pending Individual and Facility KYB documents/photos, approve new Recyclers, or issue rejection feedback (`/staff/applications`) |
| 36 | Transaction Complaint Resolution | Dispute Resolution | Enables Staff to see each complaint's stage (before receipt, before confirmation, or within 7 days after confirmation), inspect receipt/chat evidence, resolve disputes, and apply warnings (`/staff/complaints`) |
| 37 | User & Recycler Account Moderation | Account Governance | Allows Staff to search User and Recycler accounts, inspect activity status, and suspend or reactivate accounts when violations occur (`/staff/accounts`) |
| 38 | Blog Post Editor | Content Management | Provides a rich editor for Staff to draft, upload cover images, and submit educational articles to Admin approval (`/staff/blog`) |
| 39 | EcoFacts Content Management | Content Management | Allows Staff to create, edit, and organize environmental trivia/EcoFact cards tied to tree progress (`/staff/ecofacts`) |
| 40 | Gifts & Voucher Inventory Management | Gamification Governance | Lets Staff configure redeemable reward items, Green Point costs, stock quotas, and voucher availability (`/staff/gifts`) |
| 41 | Admin System Dashboard | Admin Portal | Displays high-level platform KPIs across AI scans, active recyclers, transaction volume, and package revenue (`/admin`) |
| 42 | System Reports & Analytics Export | Analytics & Reporting | Provides filterable operational and financial charts plus PII-masked CSV exports (`BR-ADM-06`) (`/admin/reports`) |
| 43 | Staff Account Management | Admin Governance | Allows Admins to create, enable/disable, and manage operational Staff accounts (`/admin/staff`) |
| 44 | Dynamic Staff Permission Matrix | Access Control | Enables Admins to assign or revoke fine-grained `[HasPermission]` capabilities for each Staff member with real-time cache invalidation (`/admin/permissions`) |
| 45 | Blog Publishing Approval | Content Moderation | Allows Admins to review pending Staff blog drafts and approve or reject publication to the public portal (`/admin/blog`) |
| 46 | Master Waste Categories Management | AI & Trade Catalog | Lets Admins configure the 10 standard waste classes, commercial `IsRecyclable` flags, and `IsActive` toggles enforced across AI Scanner and Trade (`/admin/categories`) |
| 47 | Waste Sorting Policy & Rule Engine | AI Rule Engine | Enables Admins to edit disposal instructions, preparation checklists, and bin colors synchronized with FastAPI `rules.json` (`/admin/policy`) |
| 48 | Gamification & Virtual Tree Rules Config | Gamification Config | Allows Admins to tune daily check-in bonuses, Eco-Ad point caps, and Virtual Tree moisture/growth formulas (`/admin/gamification`) |
| 49 | Leaderboard Rules Config | Gamification Config | Enables Admins to adjust leaderboard ranking periods, scoring weights, and top-contributor criteria (`/admin/leaderboard`) |
| 50 | Service Packages & Fee Configuration | Package Config | Lets Admins create and adjust VIP/PRO package pricing, durations, entitlements, and eligibility parameters (`/admin/fees`) |
| 51 | VietQR & Payment Reconciliation | Financial Reconciliation | Displays VietQR / PayOS service orders, HMAC-SHA256 webhook verification logs, idempotency status, and audit reconciliation tables (`/admin/reconciliation`) |
| 52 | 404 Not Found Page | System Fallback | Displays a friendly fallback screen with navigation links back to the Home page when an unknown URL route is accessed (`/*`) |
