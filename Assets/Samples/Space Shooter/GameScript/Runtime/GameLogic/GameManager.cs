using System;
using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;
using UniFramework.Event;
using NextAsset.Loading;

public class GameManager
{
    private static GameManager s_instance;
    public static GameManager Instance
    {
        get
        {
            if (s_instance == null)
                s_instance = new GameManager();
            return s_instance;
        }
    }

    private readonly EventGroup _eventGroup = new EventGroup();
    private ResourcePackage _gamePackage;
    private MonoBehaviour _behaviour;
    private SceneHandle _sceneHandle;

    /// <summary>
    /// Game package.
    /// </summary>
    public ResourcePackage GamePackage
    {
        get
        {
            if (_gamePackage == null)
                throw new InvalidOperationException("Game package has not been set. Call SetGamePackage before loading game assets.");
            return _gamePackage;
        }
    }

    /// <summary>
    /// Whether a game package has been set.
    /// </summary>
    public bool HasGamePackage => _gamePackage != null;

    /// <summary>
    /// Sets the game package.
    /// </summary>
    public void SetGamePackage(ResourcePackage gamePackage)
    {
        _gamePackage = gamePackage ?? throw new ArgumentNullException(nameof(gamePackage));
    }

    /// <summary>
    /// Sets the coroutine runner.
    /// </summary>
    public void SetBehaviour(MonoBehaviour behaviour)
    {
        _behaviour = behaviour ?? throw new ArgumentNullException(nameof(behaviour));
    }

    private GameManager()
    {
        // Register event listeners.
        _eventGroup.AddListener<SceneChangeToHomeEvent>(OnHandleEventMessage);
        _eventGroup.AddListener<SceneChangeToBattleEvent>(OnHandleEventMessage);
    }

    /// <summary>
    /// Starts a coroutine.
    /// </summary>
    public void StartCoroutine(IEnumerator enumerator)
    {
        if (enumerator == null)
            throw new ArgumentNullException(nameof(enumerator));
        if (_behaviour == null)
            throw new InvalidOperationException("Coroutine runner has not been set. Call SetBehaviour before starting coroutines.");

        _behaviour.StartCoroutine(enumerator);
    }

    /// <summary>
    /// Handles event messages.
    /// </summary>
    private void OnHandleEventMessage(IEventMessage message)
    {
        if (message is SceneChangeToHomeEvent)
        {
            LoadScene("scene_home");
        }
        else if (message is SceneChangeToBattleEvent)
        {
            LoadScene("scene_battle");
        }
    }

    /// <summary>
    /// Loads a scene by address and releases the previous scene handle.
    /// </summary>
    private void LoadScene(string address)
    {
        if (_sceneHandle != null)
        {
            _sceneHandle.Release();
            _sceneHandle = null;
        }

        _sceneHandle = GamePackage.LoadSceneAsync(address, LoadSceneMode.Single, true, 100);
    }
}
