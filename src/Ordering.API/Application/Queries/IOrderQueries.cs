namespace eShop.Ordering.API.Application.Queries;

public interface IOrderQueries
{
    Task<Order> GetOrderAsync(int id);

    // False for an order that does not exist; true for an order without a buyer, so that it fails closed.
    Task<bool> IsOrderOfAnotherUserAsync(int orderId, string userId);

    Task<IEnumerable<OrderSummary>> GetOrdersFromUserAsync(string userId);

    Task<IEnumerable<CardType>> GetCardTypesAsync();
}
