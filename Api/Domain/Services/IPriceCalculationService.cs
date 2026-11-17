using Microsoft.EntityFrameworkCore;
using Nemedi.CRM.Domain.Entities;
using Nemedi.CRM.Infrastructure.Data;

namespace Nemedi.CRM.Domain.Services;

public interface IPriceCalculationService {
	Task<decimal> CalculatePriceAsync(Guid productId, Guid productPresentationId, string priceListCode);
	Task<decimal> CalculateDiscountedPriceAsync(decimal basePrice, decimal discountPercentage);
	Task RecalculateAllPricesAsync();
	Task RecalculateProductPricesAsync(Guid productId);
	Task<Dictionary<string, decimal>> GetPricePreviewAsync(Guid productId, Guid productPresentationId, IEnumerable<string> priceListCodes);
}

public class PriceCalculationService : IPriceCalculationService {
	private readonly ApplicationDbContext _context;

	public PriceCalculationService(ApplicationDbContext context) {
		_context = context;
	}

	public async Task<decimal> CalculatePriceAsync(Guid productId, Guid productPresentationId, string priceListCode) {
		var priceListItem = await _context.PriceListsItems
				.Include(pli => pli.PriceList)
				.FirstOrDefaultAsync(pli =>
						pli.ProductId == productId &&
						pli.ProductPresentationId == productPresentationId &&
						pli.PriceList.Name == priceListCode &&
						pli.PriceList.IsActive);

		if (priceListItem == null) {
			// Product no longer has UnitPrice — return 0 as fallback
			return 0m;
		}

		// Sprint 2: Price es NULLable (override de %); este servicio legacy solo entiende precio fijo
		return CalculateDiscountedPriceAsync(priceListItem.Price ?? 0m, priceListItem.DiscountPercentage).Result;
	}

	public Task<decimal> CalculateDiscountedPriceAsync(decimal basePrice, decimal discountPercentage) {
		if (discountPercentage <= 0) return Task.FromResult(basePrice);
		if (discountPercentage >= 100) return Task.FromResult(0m);

		var discount = basePrice * (discountPercentage / 100);
		return Task.FromResult(basePrice - discount);
	}

	public async Task RecalculateAllPricesAsync() {
		var priceLists = await _context.PriceLists
				.Where(pl => pl.IsActive)
				.Include(pl => pl.Items)
				.ToListAsync();

		foreach (var priceList in priceLists) {
			await RecalculatePriceListAsync(priceList.Id);
		}
	}

	public async Task RecalculateProductPricesAsync(Guid productId) {
		var priceListItems = await _context.PriceListsItems
				.Where(pli => pli.ProductId == productId)
				.ToListAsync();

		foreach (var item in priceListItems) {
			// Recalculate based on business rules
			var basePrice = await GetBasePriceAsync(item.ProductId, item.ProductPresentationId);
			item.Price = basePrice;
			// Apply discount rules here
		}

		await _context.SaveChangesAsync();
	}

	public async Task<Dictionary<string, decimal>> GetPricePreviewAsync(Guid productId, Guid productPresentationId, IEnumerable<string> priceListCodes) {
		var result = new Dictionary<string, decimal>();

		foreach (var code in priceListCodes) {
			var price = await CalculatePriceAsync(productId, productPresentationId, code);
			result[code] = price;
		}

		return result;
	}

	private Task<decimal> GetBasePriceAsync(Guid productId, Guid productPresentationId) {
		// Product no longer has UnitPrice, ProductPresentation no longer has Price — return 0 as fallback
		return Task.FromResult(0m);
	}

	private async Task RecalculatePriceListAsync(Guid priceListId) {
		var items = await _context.PriceListsItems
				.Where(pli => pli.PriceListId == priceListId)
				.ToListAsync();

		foreach (var item in items) {
			var basePrice = await GetBasePriceAsync(item.ProductId, item.ProductPresentationId);
			item.Price = basePrice;
			// Apply price list specific rules here
		}

		await _context.SaveChangesAsync();
	}
}