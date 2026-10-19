using System;
using System.Collections.Generic;
using UnityEngine;
using UniFramework.Event;
using UniFramework.Utility;
using NextAsset.Loading;
using Random = UnityEngine.Random;

[Serializable]
public class RoomBoundary
{
    public float xMin, xMax, zMin, zMax;
}

/// <summary>
/// Battle room.
/// </summary>
public class BattleRoom
{
    private enum ESteps
    {
        None,
        Ready,
        SpawnEnemy,
        WaitSpawn,
        WaitWave,
        GameOver,
    }

    private readonly EventGroup _eventGroup = new EventGroup();
    private GameObject _roomRoot;

    // Level parameters.
    private const int EnemyCount = 10;
    private const int EnemyScore = 10;
    private const int AsteroidScore = 1;
    private readonly Vector3 _spawnValues = new Vector3(6, 0, 20);
    private readonly string[] _entityLocations = new string[]
    {
        "asteroid01", "asteroid02", "asteroid03", "enemy_ship"
    };

    private ESteps _steps = ESteps.None;
    private int _totalScore = 0;
    private int _waveSpawnCount = 0;

    private readonly UniTimer _startWaitTimer = UniTimer.CreateOnceTimer(1f);
    private readonly UniTimer _spawnWaitTimer = UniTimer.CreateOnceTimer(0.75f);
    private readonly UniTimer _waveWaitTimer = UniTimer.CreateOnceTimer(4f);
    private readonly List<AssetHandle> _handles = new List<AssetHandle>(1000);
    private readonly List<PendingEntity> _pendingEntities = new List<PendingEntity>();

    /// <summary>An entity waiting for its prefab load to complete.</summary>
    private struct PendingEntity
    {
        public AssetHandle Handle;
        public bool SetPose;
        public Vector3 Position;
        public Quaternion Rotation;
    }


    /// <summary>
    /// Initializes the room.
    /// </summary>
    public void InitRoom()
    {
        // Create room root object.
        _roomRoot = new GameObject("BattleRoom");

        // Listen for game events.
        _eventGroup.AddListener<BattlePlayerDeadEvent>(OnHandleEventMessage);
        _eventGroup.AddListener<BattleEnemyDeadEvent>(OnHandleEventMessage);
        _eventGroup.AddListener<BattleAsteroidExplosionEvent>(OnHandleEventMessage);
        _eventGroup.AddListener<BattlePlayerFireBulletEvent>(OnHandleEventMessage);
        _eventGroup.AddListener<BattleEnemyFireBulletEvent>(OnHandleEventMessage);

        _steps = ESteps.Ready;
    }

    /// <summary>
    /// Destroys the room.
    /// </summary>
    public void DestroyRoom()
    {
        if (_eventGroup != null)
            _eventGroup.RemoveAllListener();

        if (_roomRoot != null)
            GameObject.Destroy(_roomRoot);

        _pendingEntities.Clear();

        foreach(var handle in _handles)
        {
            handle.Release();
        }
        _handles.Clear();
    }

    /// <summary>
    /// Updates the room.
    /// </summary>
    public void UpdateRoom()
    {
        PumpPendingEntities();

        if (_steps == ESteps.None || _steps == ESteps.GameOver)
            return;

        if (_steps == ESteps.Ready)
        {
            if (_startWaitTimer.Update(Time.deltaTime))
            {
                // Spawn entity.
                CreateEntity("player_ship", false, Vector3.zero, Quaternion.identity);
                _steps = ESteps.SpawnEnemy;
            }
        }

        if (_steps == ESteps.SpawnEnemy)
        {
            var enemyLocation = _entityLocations[Random.Range(0, 4)];
            Vector3 spawnPosition = new Vector3(Random.Range(-_spawnValues.x, _spawnValues.x), _spawnValues.y, _spawnValues.z);
            Quaternion spawnRotation = Quaternion.identity;

            // Spawn entity.
            CreateEntity(enemyLocation, true, spawnPosition, spawnRotation);

            _waveSpawnCount++;
            if (_waveSpawnCount >= EnemyCount)
            {
                _steps = ESteps.WaitWave;
            }
            else
            {
                _steps = ESteps.WaitSpawn;
            }
        }

        if (_steps == ESteps.WaitSpawn)
        {
            if (_spawnWaitTimer.Update(Time.deltaTime))
            {
                _spawnWaitTimer.Reset();
                _steps = ESteps.SpawnEnemy;
            }
        }

        if (_steps == ESteps.WaitWave)
        {
            if (_waveWaitTimer.Update(Time.deltaTime))
            {
                _waveWaitTimer.Reset();
                _waveSpawnCount = 0;
                _steps = ESteps.SpawnEnemy;
            }
        }
    }

    /// <summary>
    /// Loads an entity prefab and instantiates it under the room root.
    /// </summary>
    private void CreateEntity(string location, bool setPose, Vector3 position, Quaternion rotation)
    {
        var assetHandle = GameManager.Instance.GamePackage.LoadAssetAsync(location, typeof(GameObject), 100);
        _handles.Add(assetHandle);
        _pendingEntities.Add(new PendingEntity
        {
            Handle = assetHandle,
            SetPose = setPose,
            Position = position,
            Rotation = rotation,
        });
    }

    /// <summary>Instantiates every entity whose prefab finished loading; failed loads are dropped.</summary>
    private void PumpPendingEntities()
    {
        for (int i = _pendingEntities.Count - 1; i >= 0; i--)
        {
            PendingEntity pending = _pendingEntities[i];
            if (pending.Handle == null || !pending.Handle.IsDone)
                continue;

            _pendingEntities.RemoveAt(i);
            if (!pending.Handle.IsSucceeded)
                continue;

            if (pending.Handle.Instantiate(_roomRoot.transform, false) is GameObject entity && pending.SetPose)
            {
                entity.transform.SetPositionAndRotation(pending.Position, pending.Rotation);
            }
        }
    }

    /// <summary>
    /// Handles event messages.
    /// </summary>
    /// <param name="message"></param>
    private void OnHandleEventMessage(IEventMessage message)
    {
        if (message is BattlePlayerDeadEvent)
        {
            var msg = message as BattlePlayerDeadEvent;

            // Create explosion effect.
            CreateEntity("explosion_player", true, msg.Position, msg.Rotation);

            _steps = ESteps.GameOver;
            BattleGameOverEvent.SendEventMessage();
        }
        else if (message is BattleEnemyDeadEvent)
        {
            var msg = message as BattleEnemyDeadEvent;

            // Create explosion effect.
            CreateEntity("explosion_enemy", true, msg.Position, msg.Rotation);

            _totalScore += EnemyScore;
            BattleScoreChangedEvent.SendEventMessage(_totalScore);
        }
        else if (message is BattleAsteroidExplosionEvent)
        {
            var msg = message as BattleAsteroidExplosionEvent;

            // Create explosion effect.
            CreateEntity("explosion_asteroid", true, msg.Position, msg.Rotation);

            _totalScore += AsteroidScore;
            BattleScoreChangedEvent.SendEventMessage(_totalScore);
        }
        else if (message is BattlePlayerFireBulletEvent)
        {
            var msg = message as BattlePlayerFireBulletEvent;

            // Create bullet entity.
            CreateEntity("player_bullet", true, msg.Position, msg.Rotation);
        }
        else if (message is BattleEnemyFireBulletEvent)
        {
            var msg = message as BattleEnemyFireBulletEvent;

            // Create bullet entity.
            CreateEntity("enemy_bullet", true, msg.Position, msg.Rotation);
        }
    }
}