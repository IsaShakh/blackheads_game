using System;
using System.Collections.Generic;
using Blackheads.Session;
using UnityEngine;

namespace Blackheads.Gestures
{
    public readonly struct ScrapeLimits
    {
        public readonly string SupportHash;
        public readonly double MaxDiameterM, MaxDepthM, MaxHardness;

        public ScrapeLimits(string supportHash, double maxDiameterM, double maxDepthM, double maxHardness) =>
            (SupportHash, MaxDiameterM, MaxDepthM, MaxHardness) = (supportHash, maxDiameterM, maxDepthM, maxHardness);
    }

    public sealed class Placement
    {
        public readonly int Id, Site;
        public readonly byte Kind;
        public readonly string Zone, SupportHash;
        public readonly Anchor Anchor;
        public readonly float RadiusM;
        public readonly Shape Shape;
        public readonly IReadOnlyList<Route> Routes;
        public readonly bool Active;

        public Placement(int id, string zone, Anchor anchor, int site, float radiusM, string supportHash,
            Shape shape, params Route[] routes)
        {
            Id = id;
            Active = true;
            Zone = zone;
            Anchor = anchor;
            Site = site;
            RadiusM = radiusM;
            SupportHash = supportHash;
            Kind = shape.Kind;
            Shape = shape;
            Routes = Array.AsReadOnly((Route[])(routes ?? Array.Empty<Route>()).Clone());
        }

        public Placement(byte background, string zone, Anchor anchor, int site, float radiusM, string supportHash)
            : this(0, zone, anchor, site, radiusM, supportHash, default)
        {
            Kind = background;
            Active = false;
        }

        // docs/technical/imperfections/README.md, "Шесть зон". This only ranks first samples.
        static readonly byte[,] Weights =
        {
            {3,2,2,1,3,1}, {2,2,3,1,3,1}, {1,3,2,1,3,0}, {1,3,2,0,1,0},
            {1,3,2,0,2,1}, {1,3,2,0,1,0}, {0,1,0,0,3,2}, {3,2,1,0,1,0},
            {3,2,2,1,2,0}, {2,3,2,2,1,1}, {3,3,2,1,2,1}, {1,3,2,0,2,2}
        };

        public static int FirstSampleWeight(byte kind, string zone)
        {
            int column = zone switch
            {
                "nose" => 0, "cheek" or "left-cheek" or "right-cheek" => 1, "forehead" => 2,
                "glabella" => 3, "chin" => 4, "jaw" => 5, _ => -1
            };
            return column < 0 || kind is < 1 or > 12 ? 0 : Weights[kind-1, column];
        }

        public static bool CanScrapeFromRest(in Shape shape, in ScrapeLimits limits) =>
            shape.Kind == 1 && shape.MouthDiameterMeters > 0 &&
            !string.IsNullOrEmpty(limits.SupportHash) &&
            double.IsFinite(limits.MaxDiameterM) && shape.MouthDiameterMeters <= limits.MaxDiameterM &&
            double.IsFinite(limits.MaxDepthM) && shape.DepthMeters <= limits.MaxDepthM &&
            limits.MaxHardness <= 1 && shape.Hardness <= limits.MaxHardness;

        internal SessionTarget Definition(in ScrapeLimits limits)
        {
            var form = Shape;
            if (Kind == 1)
                form = new Shape(form.DepthMeters, form.Hardness,
                    SupportHash == limits.SupportHash && CanScrapeFromRest(form, limits), form.MouthDiameterMeters);
            // K5 already validated the partition, shares and visible tips of each StrandGroup.
            return new SessionTarget(Id, Kind, Zone, form.Groups?.Count ?? 1, form);
        }

        internal NoseLayout.Binding Binding => new() { id = Id, triangle = Anchor.Triangle, weights = Anchor.Weights };
    }

    public sealed class Route
    {
        public readonly int Id;
        public readonly IReadOnlyList<RouteStep> Steps;
        public readonly string Side;
        public readonly ToolPose? LastValidPose;

        public Route(int id, params RouteStep[] steps) =>
            (Id, Steps) = (id, Array.AsReadOnly((RouteStep[])(steps ?? Array.Empty<RouteStep>()).Clone()));

        internal Route(int id, string side, ToolPose? pose, params RouteStep[] steps) : this(id,steps) =>
            (Side, LastValidPose) = (side, pose);
    }

    public readonly struct RouteStep
    {
        public readonly ToolCode Tool;
        public readonly int Part;
        public readonly double Seconds;
        public readonly Camera View;
        public readonly Matrix4x4 ViewMatrix, Projection;
        public readonly Footprint Contact;
        public readonly Footprint? Landing;
        public readonly ViewSample Frame;
        public readonly IReadOnlyList<TouchSample> Samples;

        internal RouteStep(ToolCode tool, int part, ViewSample frame, params TouchSample[] samples) : this()
        {
            Tool = tool;
            Part = part;
            Frame = frame;
            ViewMatrix = frame.View;
            Projection = frame.Projection;
            Seconds = samples[^1].At;
            Samples = Array.AsReadOnly((TouchSample[])samples.Clone());
        }

        public RouteStep(ToolCode tool, int part, double seconds, Camera view, Footprint contact,
            Footprint? landing = null) : this()
        {
            (Tool, Part, Seconds, View, Contact, Landing) = (tool, part, seconds, view, contact, landing);
            ViewMatrix = view ? view.worldToCameraMatrix : default;
            Projection = view ? view.projectionMatrix : default;
        }
    }
}
