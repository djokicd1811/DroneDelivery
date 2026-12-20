using Microsoft.ServiceFabric.Services.Client;
using Microsoft.ServiceFabric.Services.Remoting.Client;
using Models;

namespace Common;

/// <summary>Adrese servisa u klasteru (moraju odgovarati imenima iz StartupServices.xml).</summary>
public static class ServiceUris
{
    public static readonly Uri Orchestrator = new("fabric:/DroneDelivery/DeliveryOrchestrator");
    public static readonly Uri Order = new("fabric:/DroneDelivery/OrderService");
    public static readonly Uri Drone = new("fabric:/DroneDelivery/DroneService");
    public static readonly Uri Airspace = new("fabric:/DroneDelivery/AirspaceService");
}

/// <summary>Ključ particije za svaki servis, na jednom mjestu.</summary>
public static class PartitionKeys
{
    public static ServicePartitionKey ForUser(string userId) => new(World.HashKey(userId));
    public static ServicePartitionKey ForOrder(Guid orderId) => new(World.HashKey(orderId));
    public static ServicePartitionKey ForSector(int x, int y) => new(World.HashKey(World.SectorId(x, y)));
    public static ServicePartitionKey ForZone(int zoneId) => new(World.ZoneKey(zoneId)); // imenovana
}

/// <summary>Kratki pozivi: Proxies.Order("user3").GetAccountAsync("user3")</summary>
public static class Proxies
{
    public static IOrderService Order(string userId) =>
        ServiceProxy.Create<IOrderService>(ServiceUris.Order, PartitionKeys.ForUser(userId));

    public static IDeliveryOrchestrator Orchestrator(Guid orderId) =>
        ServiceProxy.Create<IDeliveryOrchestrator>(ServiceUris.Orchestrator, PartitionKeys.ForOrder(orderId));

    public static IDroneService Drone(int zoneId) =>
        ServiceProxy.Create<IDroneService>(ServiceUris.Drone, PartitionKeys.ForZone(zoneId));

    public static IAirspaceService Airspace(int x, int y) =>
        ServiceProxy.Create<IAirspaceService>(ServiceUris.Airspace, PartitionKeys.ForSector(x, y));
}