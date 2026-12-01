using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 读取地形上已经刷好的树，按「同一种网格 + 同一份材质 + 同一级细节」合成实例化绘制。
/// 播放时会暂时把地形的 Tree Distance 设为 0，避免地形系统再按棵提交一次。
/// </summary>
[DisallowMultipleComponent]
public class TerrainTreeInstanceRenderer : MonoBehaviour
{
    private const int MaximumInstancesPerDrawCall = 1023;

    [Header("绘制")]
    [Tooltip("超过这个距离的树不画。0 表示不限制。原来的地形 Tree Distance 是 120。")]
    [SerializeField] private float maximumDrawDistance = 120f;
    [SerializeField] private bool drawShadows = true;
    [SerializeField] private bool showStatistics = true;

    [Header("调试")]
    [SerializeField] private int visibleTreeCount;
    [SerializeField] private int drawBatchCount;

    private readonly List<Terrain> terrainComponents = new List<Terrain>();
    private readonly Dictionary<Terrain, float> originalTreeDistanceByTerrain = new Dictionary<Terrain, float>();
    private readonly Dictionary<GameObject, CachedTreePrototype> cachedTreePrototypeByPrefab = new Dictionary<GameObject, CachedTreePrototype>();
    private readonly Plane[] cameraFrustumPlanes = new Plane[6];
    private readonly Matrix4x4[] drawMatrixScratch = new Matrix4x4[MaximumInstancesPerDrawCall];

    private bool missingCameraWarningShown;

    private void OnDisable()
    {
        RestoreTerrainTreeDistance();
    }

    private void LateUpdate()
    {
        Camera camera = Camera.main;
        if (camera == null)
        {
            if (!missingCameraWarningShown)
            {
                missingCameraWarningShown = true;
                Debug.LogWarning("场景里没有标签为 Main Camera 的相机，树木实例化绘制已跳过。", this);
            }

            return;
        }

        RefreshTerrains();
        SuppressTerrainTreeRendering();
        ClearInstanceMatrices();
        GeometryUtility.CalculateFrustumPlanes(camera, cameraFrustumPlanes);

        visibleTreeCount = 0;
        for (int terrainIndex = 0; terrainIndex < terrainComponents.Count; terrainIndex++)
        {
            AppendTerrainTrees(terrainComponents[terrainIndex], camera);
        }

        drawBatchCount = SubmitInstanceBatches();
    }

    private void RefreshTerrains()
    {
        terrainComponents.Clear();
        Terrain[] foundTerrains = FindObjectsByType<Terrain>(FindObjectsSortMode.None);
        for (int terrainIndex = 0; terrainIndex < foundTerrains.Length; terrainIndex++)
        {
            Terrain terrainComponent = foundTerrains[terrainIndex];
            if (terrainComponent != null && terrainComponent.terrainData != null)
            {
                terrainComponents.Add(terrainComponent);
            }
        }
    }

    private void SuppressTerrainTreeRendering()
    {
        for (int terrainIndex = 0; terrainIndex < terrainComponents.Count; terrainIndex++)
        {
            Terrain terrainComponent = terrainComponents[terrainIndex];
            if (!originalTreeDistanceByTerrain.ContainsKey(terrainComponent))
            {
                originalTreeDistanceByTerrain.Add(terrainComponent, terrainComponent.treeDistance);
            }

            if (terrainComponent.treeDistance > 0f)
            {
                terrainComponent.treeDistance = 0f;
            }
        }
    }

    private void RestoreTerrainTreeDistance()
    {
        foreach (KeyValuePair<Terrain, float> entry in originalTreeDistanceByTerrain)
        {
            if (entry.Key != null)
            {
                entry.Key.treeDistance = entry.Value;
            }
        }

        originalTreeDistanceByTerrain.Clear();
    }

    private void ClearInstanceMatrices()
    {
        foreach (CachedTreePrototype cachedTreePrototype in cachedTreePrototypeByPrefab.Values)
        {
            for (int levelIndex = 0; levelIndex < cachedTreePrototype.levelsOfDetail.Length; levelIndex++)
            {
                InstanceBatch[] batches = cachedTreePrototype.levelsOfDetail[levelIndex].batches;
                for (int batchIndex = 0; batchIndex < batches.Length; batchIndex++)
                {
                    batches[batchIndex].instanceMatrices.Clear();
                }
            }
        }
    }

    private void AppendTerrainTrees(Terrain terrainComponent, Camera camera)
    {
        TerrainData terrainData = terrainComponent.terrainData;
        TreePrototype[] treePrototypes = terrainData.treePrototypes;
        int treeCount = terrainData.treeInstanceCount;
        Vector3 terrainSize = terrainData.size;
        Vector3 terrainPosition = terrainComponent.transform.position;
        Quaternion terrainRotation = terrainComponent.transform.rotation;
        float maximumDrawDistanceSquared = maximumDrawDistance * maximumDrawDistance;

        for (int treeIndex = 0; treeIndex < treeCount; treeIndex++)
        {
            TreeInstance treeInstance = terrainData.GetTreeInstance(treeIndex);
            if (treeInstance.prototypeIndex < 0 || treeInstance.prototypeIndex >= treePrototypes.Length)
            {
                continue;
            }

            CachedTreePrototype cachedTreePrototype = GetCachedTreePrototype(treePrototypes[treeInstance.prototypeIndex]);
            if (cachedTreePrototype == null)
            {
                continue;
            }

            Vector3 scaledPosition = Vector3.Scale(treeInstance.position, terrainSize);
            Vector3 worldPosition = terrainPosition + terrainRotation * scaledPosition;
            Vector3 instanceScale = new Vector3(treeInstance.widthScale, treeInstance.heightScale, treeInstance.widthScale);
            Quaternion instanceRotation = terrainRotation * Quaternion.AngleAxis(treeInstance.rotation * Mathf.Rad2Deg, Vector3.up);
            Vector3 referenceWorldPosition = worldPosition + instanceRotation * Vector3.Scale(cachedTreePrototype.localReferencePoint, instanceScale);

            if (maximumDrawDistance > 0f)
            {
                float distanceSquared = (camera.transform.position - referenceWorldPosition).sqrMagnitude;
                if (distanceSquared > maximumDrawDistanceSquared)
                {
                    continue;
                }
            }

            float worldSize = cachedTreePrototype.size * Mathf.Max(treeInstance.widthScale, treeInstance.heightScale);
            Bounds treeBounds = new Bounds(referenceWorldPosition, Vector3.one * Mathf.Max(worldSize, 0.5f));
            if (!GeometryUtility.TestPlanesAABB(cameraFrustumPlanes, treeBounds))
            {
                continue;
            }

            int levelOfDetailIndex = SelectLevelOfDetail(cachedTreePrototype, camera, referenceWorldPosition, worldSize);
            InstanceBatch[] batches = cachedTreePrototype.levelsOfDetail[levelOfDetailIndex].batches;
            Matrix4x4 instanceMatrix = Matrix4x4.TRS(worldPosition, instanceRotation, instanceScale);
            for (int batchIndex = 0; batchIndex < batches.Length; batchIndex++)
            {
                batches[batchIndex].instanceMatrices.Add(instanceMatrix);
            }

            visibleTreeCount++;
        }
    }

    private CachedTreePrototype GetCachedTreePrototype(TreePrototype treePrototype)
    {
        GameObject prefab = treePrototype.prefab;
        if (prefab == null)
        {
            return null;
        }

        if (cachedTreePrototypeByPrefab.TryGetValue(prefab, out CachedTreePrototype cachedTreePrototype))
        {
            return cachedTreePrototype;
        }

        cachedTreePrototype = CreateCachedTreePrototype(treePrototype);
        cachedTreePrototypeByPrefab.Add(prefab, cachedTreePrototype);
        return cachedTreePrototype;
    }

    private static CachedTreePrototype CreateCachedTreePrototype(TreePrototype treePrototype)
    {
        if (treePrototype.prefab == null)
        {
            return null;
        }

        LODGroup levelOfDetailGroup = treePrototype.prefab.GetComponent<LODGroup>();
        if (levelOfDetailGroup != null)
        {
            return CreateCachedTreePrototypeFromLevelOfDetailGroup(levelOfDetailGroup);
        }

        return CreateCachedTreePrototypeFromRenderers(treePrototype.prefab);
    }

    private static CachedTreePrototype CreateCachedTreePrototypeFromLevelOfDetailGroup(LODGroup levelOfDetailGroup)
    {
        LOD[] sourceLevels = levelOfDetailGroup.GetLODs();
        CachedLevelOfDetail[] levelsOfDetail = new CachedLevelOfDetail[sourceLevels.Length];
        for (int levelIndex = 0; levelIndex < sourceLevels.Length; levelIndex++)
        {
            levelsOfDetail[levelIndex] = new CachedLevelOfDetail
            {
                screenRelativeTransitionHeight = sourceLevels[levelIndex].screenRelativeTransitionHeight,
                batches = CreateBatches(sourceLevels[levelIndex].renderers)
            };
        }

        return new CachedTreePrototype
        {
            size = levelOfDetailGroup.size,
            localReferencePoint = levelOfDetailGroup.localReferencePoint,
            levelsOfDetail = levelsOfDetail
        };
    }

    private static CachedTreePrototype CreateCachedTreePrototypeFromRenderers(GameObject prefab)
    {
        MeshRenderer[] meshRenderers = prefab.GetComponentsInChildren<MeshRenderer>(true);
        return new CachedTreePrototype
        {
            size = 5f,
            localReferencePoint = Vector3.up * 2f,
            levelsOfDetail = new[]
            {
                new CachedLevelOfDetail
                {
                    screenRelativeTransitionHeight = 0f,
                    batches = CreateBatches(meshRenderers)
                }
            }
        };
    }

    private static InstanceBatch[] CreateBatches(Renderer[] renderers)
    {
        List<InstanceBatch> batches = new List<InstanceBatch>();
        if (renderers == null)
        {
            return batches.ToArray();
        }

        for (int rendererIndex = 0; rendererIndex < renderers.Length; rendererIndex++)
        {
            MeshRenderer meshRenderer = renderers[rendererIndex] as MeshRenderer;
            if (meshRenderer == null)
            {
                continue;
            }

            MeshFilter meshFilter = meshRenderer.GetComponent<MeshFilter>();
            if (meshFilter == null || meshFilter.sharedMesh == null)
            {
                continue;
            }

            Mesh mesh = meshFilter.sharedMesh;
            Material[] materials = meshRenderer.sharedMaterials;
            int submeshCount = Mathf.Min(mesh.subMeshCount, materials.Length);
            for (int submeshIndex = 0; submeshIndex < submeshCount; submeshIndex++)
            {
                Material material = materials[submeshIndex];
                if (material == null)
                {
                    continue;
                }

                if (!material.enableInstancing)
                {
                    material.enableInstancing = true;
                }

                batches.Add(new InstanceBatch
                {
                    mesh = mesh,
                    material = material,
                    submeshIndex = submeshIndex,
                    instanceMatrices = new List<Matrix4x4>(256)
                });
            }
        }

        return batches.ToArray();
    }

    private static int SelectLevelOfDetail(CachedTreePrototype cachedTreePrototype, Camera camera, Vector3 worldPosition, float worldSize)
    {
        float screenRelativeHeight = CalculateScreenRelativeHeight(camera, worldPosition, worldSize);
        CachedLevelOfDetail[] levelsOfDetail = cachedTreePrototype.levelsOfDetail;
        for (int levelIndex = 0; levelIndex < levelsOfDetail.Length; levelIndex++)
        {
            if (screenRelativeHeight >= levelsOfDetail[levelIndex].screenRelativeTransitionHeight)
            {
                return levelIndex;
            }
        }

        return levelsOfDetail.Length - 1;
    }

    private static float CalculateScreenRelativeHeight(Camera camera, Vector3 worldPosition, float worldSize)
    {
        float distance = Vector3.Distance(camera.transform.position, worldPosition);
        if (distance < 0.01f)
        {
            return 1f;
        }

        float halfFieldOfViewTangent = Mathf.Tan(camera.fieldOfView * 0.5f * Mathf.Deg2Rad);
        float screenRelativeHeight = worldSize / (distance * 2f * halfFieldOfViewTangent);
        return screenRelativeHeight * QualitySettings.lodBias;
    }

    private int SubmitInstanceBatches()
    {
        int submittedBatchCount = 0;
        ShadowCastingMode shadowCastingMode = drawShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;

        foreach (CachedTreePrototype cachedTreePrototype in cachedTreePrototypeByPrefab.Values)
        {
            if (cachedTreePrototype == null)
            {
                continue;
            }

            for (int levelIndex = 0; levelIndex < cachedTreePrototype.levelsOfDetail.Length; levelIndex++)
            {
                InstanceBatch[] batches = cachedTreePrototype.levelsOfDetail[levelIndex].batches;
                for (int batchIndex = 0; batchIndex < batches.Length; batchIndex++)
                {
                    submittedBatchCount += SubmitBatch(batches[batchIndex], shadowCastingMode);
                }
            }
        }

        return submittedBatchCount;
    }

    private int SubmitBatch(InstanceBatch batch, ShadowCastingMode shadowCastingMode)
    {
        int instanceCount = batch.instanceMatrices.Count;
        if (instanceCount == 0)
        {
            return 0;
        }

        RenderParams renderParameters = new RenderParams(batch.material)
        {
            shadowCastingMode = shadowCastingMode,
            receiveShadows = true,
            lightProbeUsage = LightProbeUsage.Off,
            reflectionProbeUsage = ReflectionProbeUsage.Off
        };

        int submittedBatchCount = 0;
        int startIndex = 0;
        while (startIndex < instanceCount)
        {
            int drawCount = Mathf.Min(MaximumInstancesPerDrawCall, instanceCount - startIndex);
            for (int copyIndex = 0; copyIndex < drawCount; copyIndex++)
            {
                drawMatrixScratch[copyIndex] = batch.instanceMatrices[startIndex + copyIndex];
            }

            Graphics.RenderMeshInstanced(renderParameters, batch.mesh, batch.submeshIndex, drawMatrixScratch, drawCount);
            startIndex += drawCount;
            submittedBatchCount++;
        }

        return submittedBatchCount;
    }

    private void OnGUI()
    {
        if (!showStatistics)
        {
            return;
        }

        GUI.Label(new Rect(12f, 12f, 480f, 24f), $"可见树 {visibleTreeCount}    树的绘制批次 {drawBatchCount}");
    }

    private sealed class CachedTreePrototype
    {
        public float size;
        public Vector3 localReferencePoint;
        public CachedLevelOfDetail[] levelsOfDetail;
    }

    private sealed class CachedLevelOfDetail
    {
        public float screenRelativeTransitionHeight;
        public InstanceBatch[] batches;
    }

    private sealed class InstanceBatch
    {
        public Mesh mesh;
        public Material material;
        public int submeshIndex;
        public List<Matrix4x4> instanceMatrices;
    }
}
