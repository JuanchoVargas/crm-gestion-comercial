using System;
using System.Linq;
using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Api.Tests.TestSupport;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Infrastructure.Data;
using Xunit;

namespace Nemedi.CRM.Api.Tests;

public class TenantFiltersTests {
	private static ApplicationDbContext CreateContext(string tenantId) {
		var options = new DbContextOptionsBuilder<ApplicationDbContext>()
				.UseInMemoryDatabase(Guid.NewGuid().ToString())
				.Options;

		var tenantSvc = new FakeTenantService(tenantId);
		return new ApplicationDbContext(options, tenantSvc);
	}

	[Fact]
	public void Presentation_Filter_Respects_Tenant() {
		// Arrange
		var t1 = "T1";
		var t2 = "T2";
		using var ctx = CreateContext(t1);

		var pr1 = new Presentation { TenantId = t1, Name = "Pres T1" };
		var pr2 = new Presentation { TenantId = t2, Name = "Pres T2" };
		ctx.Presentations.AddRange(pr1, pr2);
		ctx.SaveChanges();

		// Act
		var visible = ctx.Presentations.AsNoTracking().Select(x => x.Name).ToList();

		// Assert
		Assert.Contains("Pres T1", visible);
		Assert.DoesNotContain("Pres T2", visible);
	}

	[Fact]
	public void PriceListItem_Filter_Respects_PriceList_Tenant() {
		// Arrange
		var t1 = "T1";
		var t2 = "T2";
		using var ctx = CreateContext(t1);

		var product = new Product { TenantId = t1, Name = "Prod T1" };
		var pl1 = new PriceList { TenantId = t1, Name = "PL T1" };
		var pl2 = new PriceList { TenantId = t2, Name = "PL T2" };
		var ppId = Guid.NewGuid();
		var pli1 = new PriceListItem { PriceList = pl1, Product = product, ProductPresentationId = ppId, Price = 100 };
		var pli2 = new PriceListItem { PriceList = pl2, Product = product, ProductPresentationId = ppId, Price = 200 };

		ctx.Products.Add(product);
		ctx.PriceLists.AddRange(pl1, pl2);
		ctx.PriceListsItems.AddRange(pli1, pli2);
		ctx.SaveChanges();

		// Act
		var visible = ctx.PriceListsItems.AsNoTracking().Select(x => x.Price).ToList();

		// Assert
		Assert.Contains(100, visible);
		Assert.DoesNotContain(200, visible);
	}
}
