using System;
using UnityEngine;

static class FlightRouteTests
{
    static void Require(bool valid, string reason)
    {
        if (!valid) throw new InvalidOperationException("Flight route: " + reason);
    }

    public static void Run()
    {
        var route = new FlightRoute();
        var origin = new Vector3(12500, 1500, -32000);
        route.Add(origin);
        route.Add(origin + Vector3.forward * 750);
        route.Add(origin + Vector3.forward * 2750);
        Require(route.Gates.Count == 5, "spacing across legs");
        route.Track(origin + Vector3.up * 100);
        Require(route.PassedPoints == 0, "altitude matters");
        route.Track(origin);
        Require(route.PassedPoints == 1 && route.PassedGates == 0, "route start");
        route.Track(origin + Vector3.forward * 600);
        Require(route.PassedGates == 1 && route.SegmentPassed(1), "swept gate");
        route.Track(origin + Vector3.forward * 900);
        Require(route.PassedPoints == 2, "swept waypoint");
        route.Track(origin + Vector3.forward * 1300 + Vector3.right * 400);
        Require(route.PassedGates == 1, "outside square");
        route.Track(origin + Vector3.forward * 1400);
        route.Track(origin + Vector3.forward * 1600);
        Require(route.PassedGates == 3, "recover after missed gate");
        route.Track(origin + Vector3.forward * 2750);
        Require(route.PassedPoints == 3 && route.PassedGates == 5, "finish");
        route.Restart();
        route.Track(origin + Vector3.forward * 2750);
        Require(route.PassedPoints == 0 && route.PassedGates == 0, "no jump after restart");
        route.Track(origin);
        Require(route.PassedPoints == 1, "do not collect points in reverse");
        route.Track(origin + Vector3.forward * 800);
        for (int i = 0; i < route.Gates.Count; i++)
        {
            var gate = route.Gates[i];
            var expected = origin + Vector3.forward * (i + 1) * FlightRoute.Spacing;
            Require(Vector3.Distance(expected, gate.Center) < 0.1f, "gate position");
        }
        route.Move(1, origin + new Vector3(1000, 400, 1000));
        Require(route.PassedPoints == 1 && route.PassedGates == 0, "editing rewinds progress");
        bool passedPoint = false;
        foreach (var p in route.Path)
        {
            Require(p.y >= 1499.99f && p.y <= 1900.01f, "altitude overshoot");
            passedPoint |= p == route.Points[1];
        }
        Require(passedPoint, "curve missed waypoint");
        route.Remove(1);
        Require(route.Gates.Count == 5, "removal did not rebuild gates");
        route.Clear();
        Require(route.Gates.Count == 0 && route.Path.Count == 0 && route.Length == 0, "stale data");
        route.Add(origin);
        route.Add(origin);
        route.Add(origin + Vector3.up * 1200);
        Require(route.Gates.Count == 2, "vertical or repeated points");
        foreach (var g in route.Gates)
        {
            Require(Mathf.Abs(Vector3.Dot(g.Right, g.Up)) < 0.001f, "gate axes");
            Require(Vector3.Cross(g.Right, g.Up).y > 0.99f, "gate orientation");
        }
        route.Clear();
        route.Add(origin);
        route.Add(origin + Vector3.forward * 750);
        route.Add(origin + Vector3.forward * 1800);
        route.Track(origin + Vector3.forward * 250);
        route.Track(origin + Vector3.forward * 600);
        Require(route.PassedPoints == 0 && route.GatePassed(0) && route.SegmentPassed(1),
            "joining after the first waypoint must still enable gates");
        route.Track(origin + Vector3.forward * 850);
        Require(!route.PointPassed(0) && route.PointPassed(1) && route.PassedPoints == 1,
            "credit only the waypoint actually reached");
        route.Restart();
        route.Track(origin + Vector3.forward * 1100);
        route.Track(origin + Vector3.forward * 1650);
        Require(!route.GatePassed(0) && route.GatePassed(2) && !route.SegmentPassed(1),
            "joining a later leg must not complete earlier legs");
        route.Restart();
        route.Track(origin + Vector3.forward * 620);
        route.Track(origin + Vector3.forward * 860);
        Require(route.PointPassed(1) && !route.PointPassed(0), "rejoin without crossing a gate");
        route.Move(1, origin + Vector3.forward * 800);
        Require(!route.PointPassed(1) && route.PassedGates == 0, "reset nonconsecutive progress");
        route.Track(origin);
        route.Track(origin + Vector3.forward * 550 + Vector3.right * 240);
        route.Track(origin + Vector3.forward * 1150 + Vector3.right * 240);
        route.Track(origin + Vector3.forward * 1360);
        route.Track(origin + Vector3.forward * 1570);
        Require(route.PointPassed(0) && !route.PointPassed(1) && route.GatePassed(2),
            "recover after missing an intermediate waypoint");
        route.Track(origin + Vector3.forward * 1800);
        Require(route.PointPassed(2) && route.PassedPoints == 2, "finish with a missed waypoint");
        route.Clear();
        route.Add(origin);
        route.Add(origin + Vector3.forward * 800);
        route.Add(origin);
        route.Track(origin);
        route.Track(origin + Vector3.forward * 180);
        Require(route.PointPassed(0) && !route.PointPassed(2), "loop finish at start");
        Debug.Log("[FlightRouteTests] PASS");
    }
}
