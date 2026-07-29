using UnityEngine;
using UnityEditor;
using System.Collections.Generic;

public class RoadPlacer : EditorWindow
{
    public GameObject startPrefab;
    public GameObject roadPrefab;
    public GameObject junctionPrefab;
    public GameObject endPrefab;
    public GameObject trafficLightPrefab;
    public float pieceLength = 20f;

    // Practice section: straight road at the beginning
    public int practicePieces = 15;              // 15 × 20m = 300m practice straight

    // Junction settings
    public int junctionCount = 12;               // number of junctions for trials
    public int junctionInterval = 18;            // pieces between junctions (18 × 20m = 360m)

    // Side road settings
    public int sideRoadPieces = 3;               // 3 × 20m = 60m side road per side
    public float sideRoadStartOffset = 10f;

    [MenuItem("Tools/Road Placer")]
    public static void ShowWindow()
    {
        GetWindow<RoadPlacer>("Road Placer");
    }

    void OnGUI()
    {
        EditorGUILayout.LabelField("Road Prefabs", EditorStyles.boldLabel);
        startPrefab = (GameObject)EditorGUILayout.ObjectField("Start Prefab", startPrefab, typeof(GameObject), false);
        roadPrefab = (GameObject)EditorGUILayout.ObjectField("Road Prefab", roadPrefab, typeof(GameObject), false);
        junctionPrefab = (GameObject)EditorGUILayout.ObjectField("Junction Prefab", junctionPrefab, typeof(GameObject), false);
        endPrefab = (GameObject)EditorGUILayout.ObjectField("End Prefab", endPrefab, typeof(GameObject), false);
        trafficLightPrefab = (GameObject)EditorGUILayout.ObjectField("Traffic Light Prefab", trafficLightPrefab, typeof(GameObject), false);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Layout Settings", EditorStyles.boldLabel);
        pieceLength = EditorGUILayout.FloatField("Piece Length (m)", pieceLength);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Practice Section", EditorStyles.boldLabel);
        practicePieces = EditorGUILayout.IntField("Practice Pieces", practicePieces);
        float practiceLength = practicePieces * pieceLength;
        EditorGUILayout.HelpBox("Practice straight: " + practiceLength.ToString("F0") + "m", MessageType.Info);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Junction Settings", EditorStyles.boldLabel);
        junctionCount = EditorGUILayout.IntField("Junction Count", junctionCount);
        junctionInterval = EditorGUILayout.IntField("Interval (pieces)", junctionInterval);
        float intervalMeters = junctionInterval * pieceLength;
        float totalLength = practiceLength + junctionCount * intervalMeters;
        EditorGUILayout.HelpBox(
            "Junction spacing: " + intervalMeters.ToString("F0") + "m\n" +
            "Total road: ~" + totalLength.ToString("F0") + "m (" + junctionCount + " junctions)",
            MessageType.Info);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Side Road Settings", EditorStyles.boldLabel);
        sideRoadPieces = EditorGUILayout.IntField("Side Road Pieces (per side)", sideRoadPieces);
        sideRoadStartOffset = EditorGUILayout.FloatField("Side Road Start Offset", sideRoadStartOffset);

        EditorGUILayout.Space();
        if (GUILayout.Button("Place Road"))
        {
            PlaceRoad();
        }
    }

    void PlaceRoad()
    {
        GameObject parent = new GameObject("Road");
        int index = 0;

        // ── Start piece ──
        if (startPrefab != null)
        {
            GameObject start = (GameObject)PrefabUtility.InstantiatePrefab(startPrefab);
            start.transform.position = new Vector3(0, 0, index * pieceLength);
            start.transform.parent = parent.transform;
            start.name = "Road_Start";
            index++;
        }

        // ── Practice section: straight road, no events ──
        for (int i = 0; i < practicePieces; i++)
        {
            GameObject piece = (GameObject)PrefabUtility.InstantiatePrefab(roadPrefab);
            piece.transform.position = new Vector3(0, 0, index * pieceLength);
            piece.transform.parent = parent.transform;
            piece.name = "Road_Practice_" + i;
            index++;
        }

        Debug.Log("Practice section: " + practicePieces + " pieces (" + (practicePieces * pieceLength) + "m)");

        // ── Trial section: evenly spaced junctions ──
        int junctionNumber = 0;

        for (int j = 0; j < junctionCount; j++)
        {
            // Road pieces between junctions (or before the first junction)
            // Place (junctionInterval - 1) road pieces, then 1 junction piece
            for (int i = 0; i < junctionInterval - 1; i++)
            {
                GameObject road = (GameObject)PrefabUtility.InstantiatePrefab(roadPrefab);
                road.transform.position = new Vector3(0, 0, index * pieceLength);
                road.transform.parent = parent.transform;
                road.name = "Road_" + index;
                index++;
            }

            // Junction piece
            junctionNumber++;
            GameObject junction = (GameObject)PrefabUtility.InstantiatePrefab(junctionPrefab);
            float junctionZ = index * pieceLength;
            junction.transform.position = new Vector3(0, 0, junctionZ);
            junction.transform.parent = parent.transform;
            junction.name = "Junction_" + junctionNumber;
            index++;

            // Side roads
            PlaceSideRoad(parent, junctionZ, -1); // left
            PlaceSideRoad(parent, junctionZ, 1);  // right

            // Traffic lights
            if (trafficLightPrefab != null)
            {
                GameObject light1 = (GameObject)PrefabUtility.InstantiatePrefab(trafficLightPrefab);
                light1.transform.position = new Vector3(-pieceLength / 2f, 0, junctionZ - pieceLength / 2f);
                light1.transform.parent = parent.transform;
                light1.name = "TrafficLight_A_Junction_" + junctionNumber;

                GameObject light2 = (GameObject)PrefabUtility.InstantiatePrefab(trafficLightPrefab);
                light2.transform.position = new Vector3(pieceLength / 2f, 0, junctionZ + pieceLength / 2f);
                light2.transform.rotation = Quaternion.Euler(0, 180f, 0);
                light2.transform.parent = parent.transform;
                light2.name = "TrafficLight_B_Junction_" + junctionNumber;
            }
        }

        // ── End piece ──
        if (endPrefab != null)
        {
            GameObject end = (GameObject)PrefabUtility.InstantiatePrefab(endPrefab);
            end.transform.position = new Vector3(0, 0, index * pieceLength);
            end.transform.parent = parent.transform;
            end.name = "Road_End";
        }

        Debug.Log("Road placed: " + index + " pieces total, " +
                  practicePieces + " practice, " +
                  junctionNumber + " junctions (every " + (junctionInterval * pieceLength) + "m).");
    }

    void PlaceSideRoad(GameObject parent, float junctionZ, int direction)
    {
        float rotationY = (direction == 1) ? 90f : -90f;

        GameObject sideParent = new GameObject("SideRoad_" + (direction == -1 ? "L" : "R") + "_Z" + junctionZ);
        sideParent.transform.parent = parent.transform;

        for (int i = 0; i < sideRoadPieces; i++)
        {
            GameObject piece = (GameObject)PrefabUtility.InstantiatePrefab(roadPrefab);
            float xPos = direction * (sideRoadStartOffset + i * pieceLength);
            piece.transform.position = new Vector3(xPos, 0, junctionZ);
            piece.transform.rotation = Quaternion.Euler(0, rotationY, 0);
            piece.transform.parent = sideParent.transform;
            piece.name = "SideRoad_" + i;
        }

        if (endPrefab != null)
        {
            GameObject end = (GameObject)PrefabUtility.InstantiatePrefab(endPrefab);
            float xPos = direction * (sideRoadStartOffset + sideRoadPieces * pieceLength);
            end.transform.position = new Vector3(xPos, 0, junctionZ);
            end.transform.rotation = Quaternion.Euler(0, rotationY, 0);
            end.transform.parent = sideParent.transform;
            end.name = "SideRoad_End";
        }
    }
}
