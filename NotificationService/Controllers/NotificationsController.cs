using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace NotificationService;

[ApiController]
[Route("api/notifications")]
public class NotificationsController(AppDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<List<Notification>>> GetAll() =>
        await db.Notifications.AsNoTracking().OrderBy(item => item.Id).ToListAsync();

    [HttpPost]
    public async Task<ActionResult<Notification>> Create(NotificationInput input)
    {
        var item = new Notification
        {
            Title = input.Title,
            Text = input.Text,
            Type = input.Type,
        };
        db.Notifications.Add(item);
        await db.SaveChangesAsync();
        return Created($"api/notifications", item);
    }
}

