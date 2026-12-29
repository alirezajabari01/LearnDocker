using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Net;
using Polly.CircuitBreaker;
using Polly.Timeout;

namespace MissionService;

[ApiController]
[Route("api/missions")]
public class MissionsController(AppDbContext db, IHttpClientFactory clients, PersonnelResilience resilience) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<List<Mission>>> GetAll() =>
        await db.Missions.AsNoTracking().OrderBy(item => item.Id).ToListAsync();

    [HttpGet("{id:int}")]
    public async Task<ActionResult<Mission>> GetById(int id)
    {
        var item = await db.Missions.AsNoTracking().FirstOrDefaultAsync(item => item.Id == id);
        return item is null ? NotFound() : Ok(item);
    }

    [HttpPost]
    public async Task<ActionResult<Mission>> Create(MissionInput input)
    {
        var error = await ValidatePersonnel(input.PersonnelId);
        if (error is not null) return error;

        var item = new Mission
        {
            Title = input.Title,
            Description = input.Description,
            PersonnelId = input.PersonnelId,
            Type = input.Type,
        };
        db.Missions.Add(item);
        AddEvent(item, MissionEventType.NewMission);
        await db.SaveChangesAsync();
        return CreatedAtAction(nameof(GetById), new { id = item.Id }, item);
    }

    [HttpPut("{id:int}")]
    public async Task<ActionResult<Mission>> Update(int id, MissionInput input)
    {
        var item = await db.Missions.FindAsync(id);
        if (item is null) return NotFound();
        var error = await ValidatePersonnel(input.PersonnelId);
        if (error is not null) return error;

        item.Title = input.Title;
        item.Description = input.Description;
        item.PersonnelId = input.PersonnelId;
        item.Type = input.Type;
        AddEvent(item, MissionEventType.MissionChanged);
        await db.SaveChangesAsync();
        return Ok(item);
    }

    private void AddEvent(Mission item, MissionEventType type) =>
        db.MissionEvents.Add(new MissionEvent
        {
            Mission = item, Title = item.Title, Description = item.Description, Type = type
        });

    private async Task<ActionResult?> ValidatePersonnel(int personnelId)
    {
        try
        {
            var client = clients.CreateClient("Personnel");
            using var response = await resilience.Policy.ExecuteAsync(
                token => client.GetAsync($"api/personnel/{personnelId}", token),
                HttpContext.RequestAborted);
            if (response.StatusCode == HttpStatusCode.NotFound)
                return BadRequest(new { message = "Personnel does not exist." });
            if (!response.IsSuccessStatusCode)
                return StatusCode(503, new { message = "PersonnelService is unavailable." });
        }
        catch (TimeoutRejectedException)
        {
            return StatusCode(504, new { message = "PersonnelService timed out." });
        }
        catch (Exception exception) when (exception is HttpRequestException or BrokenCircuitException)
        {
            return StatusCode(503, new { message = "PersonnelService is unavailable." });
        }

        return null;
    }
}

