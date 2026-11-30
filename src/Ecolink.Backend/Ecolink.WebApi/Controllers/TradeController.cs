using Ecolink.Application.Common;
using Ecolink.Application.Dtos;
using Ecolink.Application.Interfaces;
using Ecolink.WebApi.Hubs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;

namespace Ecolink.WebApi.Controllers;

[ApiController]
[Route("api/v1/trade")]
public class TradeController : ControllerBase
{
    private readonly IGeoMatchingService _geoMatchingService;
    private readonly ITradeTransactionService _tradeService;
    private readonly ICurrentUserService _currentUser;
    private readonly ILogger<TradeController> _logger;
    private readonly IHubContext<NegotiationChatHub>? _chatHub;

    public TradeController(
        IGeoMatchingService geoMatchingService,
        ITradeTransactionService tradeService,
        ICurrentUserService currentUser,
        ILogger<TradeController> logger,
        IHubContext<NegotiationChatHub>? chatHub = null)
    {
        _geoMatchingService = geoMatchingService;
        _tradeService = tradeService;
        _currentUser = currentUser;
        _logger = logger;
        _chatHub = chatHub;
    }

    /// <summary>
    /// Tìm điểm thu gom phế liệu gần nhất theo vị trí GPS của người dùng (UC5)
    /// </summary>
    [HttpGet("partners/nearby")]
    public async Task<IActionResult> GetNearbyPartners(
        [FromQuery] double lat,
        [FromQuery] double lng,
        [FromQuery] string? category,
        [FromQuery] double radiusKm = 10.0,
        CancellationToken ct = default)
    {
        var partners = await _geoMatchingService.FindNearestPartnersAsync(lat, lng, category, radiusKm, ct);
        return Ok(partners);
    }

    /// <summary>
    /// Lấy danh sách yêu cầu bàn giao rác của người dân hoặc cơ sở thu gom đang đăng nhập (UC U-07, R-03)
    /// </summary>
    [Authorize]
    [HttpGet("orders")]
    public async Task<IActionResult> GetOrders([FromQuery] Guid? userId, CancellationToken ct = default)
    {
        var currentUserId = _currentUser.UserId;
        if (!currentUserId.HasValue || currentUserId.Value == Guid.Empty)
        {
            return Unauthorized(ApiResponse<object>.Fail("Phiên đăng nhập không hợp lệ.", "MSG-UNAUTHORIZED"));
        }

        var canInspectOtherUser = User.IsInRole("Admin") || User.IsInRole("Staff");
        var effectiveUserId = canInspectOtherUser && userId.HasValue && userId.Value != Guid.Empty
            ? userId.Value
            : currentUserId.Value;

        var orders = await _tradeService.GetUserOrdersAsync(effectiveUserId, ct);
        return Ok(ApiResponse<IEnumerable<TradeOrderDto>>.Ok(orders));
    }

    /// <summary>
    /// Tạo yêu cầu bàn giao rác đến cơ sở thu gom kèm tọa độ điểm hẹn đầu ngõ (UC U-07, BR-MTH-05)
    /// </summary>
    [Authorize]
    [HttpPost("orders")]
    public async Task<IActionResult> CreateOrder([FromBody] CreateTradeOrderRequest request, CancellationToken ct)
    {
        if (!_currentUser.UserId.HasValue || _currentUser.UserId.Value == Guid.Empty)
        {
            return Unauthorized(ApiResponse<object>.Fail("Phiên đăng nhập không hợp lệ.", "MSG-UNAUTHORIZED"));
        }

        request.UserId = _currentUser.UserId.Value;

        var order = await _tradeService.CreateTradeOrderAsync(request, ct);
        await BroadcastOrderUpdatedAsync(order, "OrderCreated", ct);
        return Ok(new
        {
            success = true,
            data = order,
            order,
            message = "Tạo đơn hẹn bàn giao rác thành công. Vui lòng đưa mã QR cho bên thu gom quét khi mang rác tới."
        });
    }

    /// <summary>
    /// Cập nhật trạng thái yêu cầu bàn giao: Nhận đơn, Từ chối hoặc Huỷ kèm lý do (UC U-08, R-03, R-04)
    /// </summary>
    [Authorize]
    [HttpPatch("orders/{orderId:guid}/status")]
    public async Task<IActionResult> UpdateOrderStatus(
        Guid orderId,
        [FromBody] UpdateTradeOrderStatusRequest request,
        CancellationToken ct = default)
    {
        if (!_currentUser.UserId.HasValue || _currentUser.UserId.Value == Guid.Empty)
        {
            return Unauthorized(ApiResponse<object>.Fail("Phiên đăng nhập không hợp lệ.", "MSG-UNAUTHORIZED"));
        }

        var callerId = _currentUser.UserId.Value;
        var updated = await _tradeService.UpdateOrderStatusAsync(orderId, callerId, request, ct);
        await BroadcastOrderUpdatedAsync(updated, "OrderStatusUpdated", ct);
        return Ok(ApiResponse<TradeOrderDto>.Ok(updated, "Cập nhật trạng thái đơn bàn giao thành công."));
    }

    /// <summary>
    /// Đổi khung giờ thu gom đề xuất khi đơn đang chờ xác nhận (UC U-08)
    /// </summary>
    [Authorize]
    [HttpPatch("orders/{orderId:guid}/time-slot")]
    public async Task<IActionResult> UpdateOrderTimeSlot(
        Guid orderId,
        [FromBody] UpdateTradeOrderTimeSlotRequest request,
        CancellationToken ct = default)
    {
        if (!_currentUser.UserId.HasValue || _currentUser.UserId.Value == Guid.Empty)
        {
            return Unauthorized(ApiResponse<object>.Fail("Phiên đăng nhập không hợp lệ.", "MSG-UNAUTHORIZED"));
        }

        var callerId = _currentUser.UserId.Value;
        var updated = await _tradeService.UpdateOrderTimeSlotAsync(orderId, callerId, request.ProposedTimeSlot, ct);
        await BroadcastOrderUpdatedAsync(updated, "OrderTimeSlotUpdated", ct);
        return Ok(ApiResponse<TradeOrderDto>.Ok(updated, "Đã cập nhật khung giờ thu gom đề xuất."));
    }

    /// <summary>
    /// Xác nhận biên nhận thu mua qua quét mã QR và chốt giao dịch (UC9, UC10)
    /// </summary>
    [Authorize]
    [HttpPost("receipts/confirm-qr")]
    public async Task<IActionResult> ConfirmReceipt([FromBody] ConfirmQrReceiptRequest request, CancellationToken ct)
    {
        try
        {
            var receipt = await _tradeService.ConfirmReceiptByQrAsync(request, ct);
            return Ok(new
            {
                success = true,
                receipt,
                message = $"Giao dịch thành công! Đã chốt {receipt.ActualWeightKg}kg rác, thanh toán {receipt.TotalAmountCash:N0} VNĐ và cộng {receipt.PointsAwarded} Điểm Xanh!"
            });
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
    }

    private async Task BroadcastOrderUpdatedAsync(TradeOrderDto order, string eventType, CancellationToken ct)
    {
        if (_chatHub == null) return;

        try
        {
            var targets = new HashSet<Guid>();
            if (order.UserId != Guid.Empty) targets.Add(order.UserId);
            if (order.RecyclerUserId.HasValue && order.RecyclerUserId.Value != Guid.Empty)
                targets.Add(order.RecyclerUserId.Value);
            if (order.PartnerId != Guid.Empty) targets.Add(order.PartnerId);

            foreach (var uid in targets)
            {
                await _chatHub.Clients.Group(NegotiationChatHub.GetUserGroupName(uid)).SendAsync("OrderChatUpdated", new
                {
                    orderId = order.Id,
                    eventType,
                    updatedAt = DateTime.UtcNow
                }, ct);
            }
        }
        catch
        {
            // Không làm gián đoạn phản hồi HTTP nếu phát tín hiệu realtime phụ trợ thất bại
        }
    }
}
