using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace PersonnelService;

[ApiController]
[Route("api/personnel")]
public class PersonnelController(AppDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<List<Personnel>>> GetAll() =>
        await db.Personnel.AsNoTracking().OrderBy(item => item.Id).ToListAsync();

    [HttpGet("{id:int}")]
    public async Task<ActionResult<Personnel>> GetById(int id)
    {
        var item = await db.Personnel.AsNoTracking().FirstOrDefaultAsync(item => item.Id == id);
        return item is null ? NotFound() : Ok(item);
    }

    [HttpPost]
    public async Task<ActionResult<Personnel>> Create(PersonnelInput input)
    {
        var exists = await db.Personnel.AnyAsync(item => item.PersonnelNumber == input.PersonnelNumber);
        if (exists)
            return Conflict(new { message = "Personnel number already exists." });

        var item = new Personnel
        {
            FirstName = input.FirstName,
            LastName = input.LastName,
            PersonnelNumber = input.PersonnelNumber,
            Role = input.Role,
        };
        db.Personnel.Add(item);
        await db.SaveChangesAsync();
        return CreatedAtAction(nameof(GetById), new { id = item.Id }, item);
    }
}

