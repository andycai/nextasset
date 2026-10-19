using UnityEngine;
using UnityEngine.UI;
using NextAsset.Loading;

public class UIHomeWindow : MonoBehaviour
{
    private Text _version;
    private GameObject _aboutView;

    private void Awake()
    {
        _version = this.transform.Find("version").GetComponent<Text>();
        _aboutView = this.transform.Find("AboutView").gameObject;

        var loginBtn = this.transform.Find("PlayGameButton").GetComponent<Button>();
        loginBtn.onClick.AddListener(OnClickPlayGameBtn);

        var aboutBtn = this.transform.Find("AboutButton").GetComponent<Button>();
        aboutBtn.onClick.AddListener(OnClickAboutBtn);

        var maskBtn = this.transform.Find("AboutView/mask").GetComponent<Button>();
        maskBtn.onClick.AddListener(OnClickMaskBtn);
    }
    private void Start()
    {
        var package = NextAssetSystem.GetPackage("DefaultPackage");
        string version = package != null && package.Manifest != null ? package.Manifest.PackageVersion : "unknown";
        _version.text = "Version: " + version;
    }

    private void OnClickPlayGameBtn()
    {
        SceneChangeToBattleEvent.SendEventMessage();
    }
    private void OnClickAboutBtn()
    {
        _aboutView.SetActive(true);
    }
    private void OnClickMaskBtn()
    {
        _aboutView.SetActive(false);
    }
}
