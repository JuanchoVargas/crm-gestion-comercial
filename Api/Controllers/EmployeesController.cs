using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Infrastructure.Data;

namespace Nemedi.CRM.Api.Controllers;

[ApiController]
[Route("api/v1/payroll/[controller]")]
public class EmployeesController : ControllerBase {
    private readonly ApplicationDbContext _context;

    public EmployeesController(ApplicationDbContext context) {
        _context = context;
    }

    [HttpGet]
    public IActionResult GetEmployees(
        [FromQuery] string? search = null,
        [FromQuery] bool? isActive = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10,
        [FromQuery] string? orderBy = "firstName") {
        // Mock data temporalmente hasta crear la entidad real
        var mockEmployees = new List<EmployeeDto>
        {
            new EmployeeDto
            {
                Id = 1,
                FirstName = "Juan",
                LastName = "Pérez",
                Role = "Vendedor",
                BaseSalary = 500000m,
                PrestationalFactor = 0.53m,
                TotalCost = 765000m,
                IsActive = true,
                CreatedAt = DateTime.Now.AddDays(-30),
                UpdatedAt = DateTime.Now.AddDays(-5)
            },
            new EmployeeDto
            {
                Id = 2,
                FirstName = "María",
                LastName = "González",
                Role = "Supervisor",
                BaseSalary = 800000m,
                PrestationalFactor = 0.53m,
                TotalCost = 1224000m,
                IsActive = true,
                CreatedAt = DateTime.Now.AddDays(-25),
                UpdatedAt = DateTime.Now.AddDays(-3)
            },
            new EmployeeDto
            {
                Id = 3,
                FirstName = "Carlos",
                LastName = "Rodríguez",
                Role = "Gerente",
                BaseSalary = 1200000m,
                PrestationalFactor = 0.53m,
                TotalCost = 1836000m,
                IsActive = true,
                CreatedAt = DateTime.Now.AddDays(-20),
                UpdatedAt = DateTime.Now.AddDays(-1)
            },
            new EmployeeDto
            {
                Id = 4,
                FirstName = "Ana",
                LastName = "Martínez",
                Role = "Vendedor",
                BaseSalary = 520000m,
                PrestationalFactor = 0.53m,
                TotalCost = 795600m,
                IsActive = false,
                CreatedAt = DateTime.Now.AddDays(-15),
                UpdatedAt = DateTime.Now.AddDays(-2)
            }
        };

        var query = mockEmployees.AsQueryable();

        // Filtros
        if (!string.IsNullOrEmpty(search)) {
            var searchLower = search.ToLower();
            query = query.Where(e =>
                e.FirstName.ToLower().Contains(searchLower) ||
                e.LastName.ToLower().Contains(searchLower) ||
                e.Role.ToLower().Contains(searchLower));
        }

        if (isActive.HasValue) {
            query = query.Where(e => e.IsActive == isActive.Value);
        }

        // Ordenamiento
        query = orderBy switch {
            "lastName" => query.OrderBy(e => e.LastName),
            "role" => query.OrderBy(e => e.Role),
            "baseSalary" => query.OrderBy(e => e.BaseSalary),
            "totalCost" => query.OrderBy(e => e.TotalCost),
            _ => query.OrderBy(e => e.FirstName)
        };

        // Paginación
        var totalItems = query.Count();
        var items = query
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToList();

        return Ok(new {
            Items = items,
            TotalItems = totalItems,
            Page = page,
            PageSize = pageSize,
            TotalPages = (int)Math.Ceiling((double)totalItems / pageSize)
        });
    }

    [HttpGet("{id}")]
    public IActionResult GetEmployee(int id) {
        var employee = new EmployeeDto {
            Id = id,
            FirstName = "Juan",
            LastName = "Pérez",
            Role = "Vendedor",
            BaseSalary = 500000m,
            PrestationalFactor = 0.53m,
            TotalCost = 765000m,
            IsActive = true,
            CreatedAt = DateTime.Now.AddDays(-30),
            UpdatedAt = DateTime.Now.AddDays(-5)
        };

        return Ok(employee);
    }

    [HttpPost("dx")]
    public IActionResult GetEmployeesForDevExtreme([FromBody] DevExtremeRequest request, [FromQuery] bool activeOnly = false) {
        // Mock data temporalmente hasta crear la entidad real
        var mockEmployees = new List<EmployeeDto>
        {
            new EmployeeDto
            {
                Id = 1,
                FirstName = "Juan",
                LastName = "Pérez",
                Role = "Vendedor",
                BaseSalary = 500000m,
                PrestationalFactor = 0.53m,
                TotalCost = 765000m,
                IsActive = true,
                CreatedAt = DateTime.Now.AddDays(-30),
                UpdatedAt = DateTime.Now.AddDays(-5)
            },
            new EmployeeDto
            {
                Id = 2,
                FirstName = "María",
                LastName = "González",
                Role = "Supervisor",
                BaseSalary = 800000m,
                PrestationalFactor = 0.53m,
                TotalCost = 1224000m,
                IsActive = true,
                CreatedAt = DateTime.Now.AddDays(-25),
                UpdatedAt = DateTime.Now.AddDays(-3)
            },
            new EmployeeDto
            {
                Id = 3,
                FirstName = "Carlos",
                LastName = "Rodríguez",
                Role = "Gerente",
                BaseSalary = 1200000m,
                PrestationalFactor = 0.53m,
                TotalCost = 1836000m,
                IsActive = true,
                CreatedAt = DateTime.Now.AddDays(-20),
                UpdatedAt = DateTime.Now.AddDays(-1)
            },
            new EmployeeDto
            {
                Id = 4,
                FirstName = "Ana",
                LastName = "Martínez",
                Role = "Vendedor",
                BaseSalary = 520000m,
                PrestationalFactor = 0.53m,
                TotalCost = 795600m,
                IsActive = false,
                CreatedAt = DateTime.Now.AddDays(-15),
                UpdatedAt = DateTime.Now.AddDays(-2)
            }
        };

        var query = mockEmployees.AsQueryable();

        // Filtro por activos
        if (activeOnly) {
            query = query.Where(e => e.IsActive);
        }

        // Filtros de DevExtreme
        if (!string.IsNullOrEmpty(request.SearchValue)) {
            var searchLower = request.SearchValue.ToLower();
            query = query.Where(e =>
                e.FirstName.ToLower().Contains(searchLower) ||
                e.LastName.ToLower().Contains(searchLower) ||
                e.Role.ToLower().Contains(searchLower));
        }

        // Ordenamiento
        if (request.Sort != null && request.Sort.Count > 0) {
            var sortField = request.Sort[0].Selector;
            var isDesc = request.Sort[0].Desc;

            query = sortField switch {
                "firstName" => isDesc ? query.OrderByDescending(e => e.FirstName) : query.OrderBy(e => e.FirstName),
                "lastName" => isDesc ? query.OrderByDescending(e => e.LastName) : query.OrderBy(e => e.LastName),
                "role" => isDesc ? query.OrderByDescending(e => e.Role) : query.OrderBy(e => e.Role),
                "baseSalary" => isDesc ? query.OrderByDescending(e => e.BaseSalary) : query.OrderBy(e => e.BaseSalary),
                "totalCost" => isDesc ? query.OrderByDescending(e => e.TotalCost) : query.OrderBy(e => e.TotalCost),
                _ => query.OrderBy(e => e.FirstName)
            };
        }

        // Total count para paginación
        var totalCount = query.Count();

        // Paginación
        var skipValue = request.Skip;
        var takeValue = request.Take;

        if (skipValue > 0) {
            query = query.Skip(skipValue);
        }

        if (takeValue > 0) {
            query = query.Take(takeValue);
        }

        var items = query.ToList();

        // Respuesta en formato DevExtreme
        var response = new {
            data = items,
            totalCount = request.RequireTotalCount ? totalCount : (int?)null
        };

        return Ok(response);
    }

    [HttpPost]
    public IActionResult CreateEmployee([FromBody] CreateEmployeeRequest request) {
        // Mock: simular creación exitosa
        var newEmployee = new EmployeeDto {
            Id = new Random().Next(100, 999),
            FirstName = request.FirstName,
            LastName = request.LastName,
            Role = request.Role,
            BaseSalary = request.BaseSalary,
            PrestationalFactor = request.PrestationalFactor,
            TotalCost = request.BaseSalary * (1 + request.PrestationalFactor),
            IsActive = request.IsActive,
            CreatedAt = DateTime.Now,
            UpdatedAt = DateTime.Now
        };

        return CreatedAtAction(nameof(GetEmployee), new { id = newEmployee.Id }, newEmployee);
    }

    [HttpPut("{id}")]
    public IActionResult UpdateEmployee(int id, [FromBody] UpdateEmployeeRequest request) {
        // Mock: simular actualización exitosa
        var updatedEmployee = new EmployeeDto {
            Id = id,
            FirstName = request.FirstName,
            LastName = request.LastName,
            Role = request.Role,
            BaseSalary = request.BaseSalary,
            PrestationalFactor = request.PrestationalFactor,
            TotalCost = request.BaseSalary * (1 + request.PrestationalFactor),
            IsActive = request.IsActive,
            CreatedAt = DateTime.Now.AddDays(-30),
            UpdatedAt = DateTime.Now
        };

        return Ok(updatedEmployee);
    }

    [HttpDelete("{id}")]
    public IActionResult DeleteEmployee(int id) {
        // Mock: simular eliminación exitosa
        return NoContent();
    }
}

// DTOs para las requests y responses
public class EmployeeDto {
    public int Id { get; set; }
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public decimal BaseSalary { get; set; }
    public decimal PrestationalFactor { get; set; }
    public decimal TotalCost { get; set; }
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public class CreateEmployeeRequest {
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public decimal BaseSalary { get; set; }
    public decimal PrestationalFactor { get; set; } = 0.53m;
    public bool IsActive { get; set; } = true;
}

public class UpdateEmployeeRequest {
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public decimal BaseSalary { get; set; }
    public decimal PrestationalFactor { get; set; } = 0.53m;
    public bool IsActive { get; set; } = true;
}

// DevExtreme request classes
public class DevExtremeRequest {
    public bool RequireTotalCount { get; set; }
    public string? SearchOperation { get; set; }
    public string? SearchValue { get; set; }
    public int Skip { get; set; }
    public int Take { get; set; }
    public object? UserData { get; set; }
    public List<SortRequest>? Sort { get; set; }
    public object? Group { get; set; }
}

public class SortRequest {
    public string Selector { get; set; } = string.Empty;
    public bool Desc { get; set; }
}