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

    /// <summary>
    /// 组件停用或退出播放时，把各地形的 Tree Distance 恢复成进入播放前的值。
    /// </summary>
    private void OnDisable()
    {
        RestoreTerrainTreeDistance();
    }

    /// <summary>
    /// 每帧在相机裁剪之后收集可见树，并按批次提交实例化绘制。
    /// 放在 LateUpdate 里，是为了用到本帧最终的相机位置和朝向。
    /// </summary>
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

    /// <summary>
    /// 重新查找场景里的地形。没有高度图数据的地形会被跳过。
    /// </summary>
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

    /// <summary>
    /// 把地形自己的树渲染关掉。每块地形原来的 Tree Distance 只记录一次，之后设为 0。
    /// </summary>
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

    /// <summary>
    /// 把记录过的 Tree Distance 写回地形，并清空记录。
    /// </summary>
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

    /// <summary>
    /// 清空上一帧留下的实例矩阵。原型和批次本身保留，避免每帧重新创建。
    /// </summary>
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

    /// <summary>
    /// 读取一块地形上的全部树实例。超出绘制距离或在相机视锥外的树会被丢掉，
    /// 剩下的按选中的细节级别写入对应批次。
    /// </summary>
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

    /// <summary>
    /// 按预制体取出已经解析过的树原型。第一次遇到时才创建并缓存。
    /// </summary>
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

    /// <summary>
    /// 从树预制体建立绘制数据。有 LOD Group 时按它的级别拆分，否则整棵树当作一级。
    /// </summary>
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

    /// <summary>
    /// 把 LOD Group 的每一级渲染器转成一批可实例化绘制的数据，并保留屏幕切换高度。
    /// </summary>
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

    /// <summary>
    /// 预制体没有 LOD Group 时，用子层级里的网格渲染器组成唯一一级细节。
    /// </summary>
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

    /// <summary>
    /// 每个网格的每个子网格单独成一批。材质没有打开 GPU Instancing 时会在这里打开。
    /// </summary>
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

    /// <summary>
    /// 按树在屏幕上的相对高度选择细节级别。高度低于某一级的切换值时，改用更粗的下一级。
    /// </summary>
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

    /// <summary>
    /// 估算物体高度占屏幕高度的比例，并乘上质量设置里的 LOD Bias。
    /// 相机几乎贴在树上时直接返回 1，避免距离过小把结果放大到没有意义。
    /// </summary>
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

    /// <summary>
    /// 把本帧收集到的所有批次提交给 GPU，并返回实际发生的绘制次数。
    /// </summary>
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

    /// <summary>
    /// 提交一批实例。单次绘制最多 1023 个，超出的部分拆成多次调用。
    /// </summary>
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

    /// <summary>
    /// 在画面左上角显示本帧可见树的数量和绘制批次数。
    /// </summary>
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
