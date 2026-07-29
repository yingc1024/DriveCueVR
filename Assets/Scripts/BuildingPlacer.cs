using UnityEngine;
using UnityEditor;
using System.Collections.Generic;

public class BuildingPlacer : EditorWindow
{
    public GameObject[] buildingPrefabs = new GameObject[0];
    public GameObject residentialPrefab;
    public float roadLength = 5000f;
    public float buildingGap = 1f;
    public float roadEdgeOffset = 12f;
    public float junctionClearance = 10f;
    public int seed = 42;

    private Vector2 scrollPos;

    [MenuItem("Tools/Building Placer")]
    public static void ShowWindow()
    {
        GetWindow<BuildingPlacer>("Building Placer");
    }

    void OnGUI()
    {
        scrollPos = EditorGUILayout.BeginScrollView(scrollPos);

        EditorGUILayout.LabelField("Building Prefabs (non-residential)", EditorStyles.boldLabel);
        int size = EditorGUILayout.IntField("Count", buildingPrefabs.Length);
        if (size != buildingPrefabs.Length)
        {
            System.Array.Resize(ref buildingPrefabs, size);
        }
        for (int i = 0; i < buildingPrefabs.Length; i++)
        {
            buildingPrefabs[i] = (GameObject)EditorGUILayout.ObjectField("  Prefab " + i, buildingPrefabs[i], typeof(GameObject), false);
        }

        EditorGUILayout.Space();
        residentialPrefab = (GameObject)EditorGUILayout.ObjectField("Residential Prefab", residentialPrefab, typeof(GameObject), false);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Layout Settings", EditorStyles.boldLabel);
        roadLength = EditorGUILayout.FloatField("Road Length", roadLength);
        buildingGap = EditorGUILayout.FloatField("Gap Between Buildings", buildingGap);
        roadEdgeOffset = EditorGUILayout.FloatField("Road Edge Offset", roadEdgeOffset);
        junctionClearance = EditorGUILayout.FloatField("Junction Clearance", junctionClearance);
        seed = EditorGUILayout.IntField("Random Seed", seed);

        EditorGUILayout.Space();
        if (GUILayout.Button("Place Buildings"))
        {
            PlaceBuildings();
        }

        EditorGUILayout.EndScrollView();
    }

    struct BuildingDims
    {
        public float widthAlongRoad;
        public float depthFromRoad;
        public float centerOffsetZ;
        public float centerOffsetX;
    }

    // Each zone is a segment of road where buildings can be placed
    struct BuildingZone
    {
        public float startZ;
        public float endZ;
    }

    BuildingDims GetDims(GameObject prefab, int side)
    {
        BuildingDims dims = new BuildingDims();
        BoxCollider col = prefab.GetComponent<BoxCollider>();
        if (col == null) col = prefab.GetComponentInChildren<BoxCollider>();

        if (col == null)
        {
            dims.widthAlongRoad = 10f;
            dims.depthFromRoad = 10f;
            dims.centerOffsetZ = 0f;
            dims.centerOffsetX = 0f;
            Debug.LogWarning("BuildingPlacer: no BoxCollider on " + prefab.name + ", using default 10x10.");
            return dims;
        }

        dims.widthAlongRoad = col.size.x;
        dims.depthFromRoad = col.size.z;

        if (side > 0)
        {
            dims.centerOffsetZ = col.center.x;
            dims.centerOffsetX = col.center.z;
        }
        else
        {
            dims.centerOffsetZ = -col.center.x;
            dims.centerOffsetX = -col.center.z;
        }

        return dims;
    }

    void PlaceBuildings()
    {
        if (residentialPrefab == null && buildingPrefabs.Length == 0)
        {
            Debug.LogError("Please assign at least one prefab.");
            return;
        }

        List<GameObject> allPrefabs = new List<GameObject>();
        int residentialIndex = -1;

        if (residentialPrefab != null)
        {
            residentialIndex = 0;
            allPrefabs.Add(residentialPrefab);
        }

        foreach (var p in buildingPrefabs)
        {
            if (p != null) allPrefabs.Add(p);
        }

        if (allPrefabs.Count == 0)
        {
            Debug.LogError("No valid prefabs assigned.");
            return;
        }

        Random.InitState(seed);

        // Find all junction Z positions
        List<float> junctionZPositions = FindJunctionZPositions();

        // Compute building zones: segments between junctions with clearance removed
        List<BuildingZone> zones = ComputeBuildingZones(junctionZPositions);

        Debug.Log("BuildingPlacer: " + zones.Count + " building zones computed from " +
                  junctionZPositions.Count + " junctions.");

        GameObject parent = new GameObject("Buildings");

        GameObject leftParent = new GameObject("Left");
        leftParent.transform.parent = parent.transform;

        GameObject rightParent = new GameObject("Right");
        rightParent.transform.parent = parent.transform;

        int totalPlaced = 0;

        // Place buildings in each zone.
        // Save random state before left side, restore before right side,
        // so both sides pick the same building sequence -> symmetric Z positions.
        foreach (var zone in zones)
        {
            Random.State savedState = Random.state;
            totalPlaced += PlaceZone(leftParent, allPrefabs, residentialIndex, -1, zone);
            Random.state = savedState;
            totalPlaced += PlaceZone(rightParent, allPrefabs, residentialIndex, 1, zone);
        }

        Debug.Log("BuildingPlacer: placed " + totalPlaced + " buildings total.");
    }

    List<BuildingZone> ComputeBuildingZones(List<float> junctionZPositions)
    {
        List<BuildingZone> zones = new List<BuildingZone>();
        float cursor = 0f;

        foreach (float jz in junctionZPositions)
        {
            float zoneEnd = jz - junctionClearance;
            if (zoneEnd > cursor)
            {
                BuildingZone zone;
                zone.startZ = cursor;
                zone.endZ = zoneEnd;
                zones.Add(zone);
            }
            cursor = jz + junctionClearance;
        }

        // Final zone after last junction
        if (cursor < roadLength)
        {
            BuildingZone zone;
            zone.startZ = cursor;
            zone.endZ = roadLength;
            zones.Add(zone);
        }

        return zones;
    }

    int PlaceZone(GameObject sideParent, List<GameObject> allPrefabs, int residentialIndex, int side, BuildingZone zone)
    {
        int lastIndex = -1;
        int consecutiveCount = 0;
        int placed = 0;

        // Fill BACKWARD from zone.endZ (the approach side of the next junction)
        // so the building nearest to the junction is guaranteed to be tight.
        // Any gap falls at zone.startZ (departure side of previous junction).
        float cursorZ = zone.endZ;

        while (cursorZ > zone.startZ)
        {
            int chosen = PickBuilding(allPrefabs, residentialIndex, lastIndex, consecutiveCount);
            BuildingDims dims = GetDims(allPrefabs[chosen], side);

            float halfW = dims.widthAlongRoad / 2f;

            // Check if this building would extend past zone start
            float buildingStartZ = cursorZ - dims.widthAlongRoad;
            if (buildingStartZ < zone.startZ)
                break;

            float buildingCenterZ = cursorZ - halfW;

            float halfD = dims.depthFromRoad / 2f;
            float xPos = side * (roadEdgeOffset + halfD) + dims.centerOffsetX;

            GameObject building = (GameObject)PrefabUtility.InstantiatePrefab(allPrefabs[chosen]);
            building.transform.position = new Vector3(xPos, 0, buildingCenterZ);
            building.transform.parent = sideParent.transform;

            if (side > 0)
                building.transform.rotation = Quaternion.Euler(0, -90, 0);
            else
                building.transform.rotation = Quaternion.Euler(0, 90, 0);

            cursorZ -= dims.widthAlongRoad + buildingGap;

            if (chosen == lastIndex)
                consecutiveCount++;
            else
                consecutiveCount = 1;

            lastIndex = chosen;
            placed++;
        }

        return placed;
    }

    List<float> FindJunctionZPositions()
    {
        List<float> positions = new List<float>();
        GameObject[] allObjects = GameObject.FindObjectsByType<GameObject>(FindObjectsSortMode.None);
        foreach (var obj in allObjects)
        {
            if (obj.name.StartsWith("Junction_"))
            {
                positions.Add(obj.transform.position.z);
            }
        }
        positions.Sort();
        if (positions.Count > 0)
            Debug.Log("BuildingPlacer: found " + positions.Count + " junctions.");
        return positions;
    }

    int PickBuilding(List<GameObject> allPrefabs, int residentialIndex, int lastIndex, int consecutiveCount)
    {
        List<int> candidates = new List<int>();

        for (int i = 0; i < allPrefabs.Count; i++)
        {
            if (i == lastIndex)
            {
                if (i == residentialIndex && consecutiveCount < 3)
                    candidates.Add(i);
                else if (i != residentialIndex)
                    continue;
            }
            else
            {
                candidates.Add(i);
            }
        }

        if (candidates.Count == 0)
        {
            for (int i = 0; i < allPrefabs.Count; i++)
            {
                if (i != lastIndex) candidates.Add(i);
            }
        }

        return candidates[Random.Range(0, candidates.Count)];
    }
}
