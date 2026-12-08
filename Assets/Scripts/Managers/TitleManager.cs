using UnityEngine;
using UnityEngine.UI;

public class TitleManager : MonoBehaviour
{
    public InputManager inputManager;
    public UserData userData;
    public Image titleImage;
    public Image rogoImage;
    public Image tap_to_startImage;
    public Sprite title_image;
    public float speed = 5.0f;
    public GameObject targetUI;
    public GameObject login_ui;
    public GameObject signup_ui;

    void Start()
    {
        titleImage.sprite = title_image;
        login_ui.SetActive(false);
        signup_ui.SetActive(false);
        inputManager.OnMouseLeftButtonClicked += OnClick;
        inputManager.OnMouseRightButtonClicked += OnClick;
    }

    // Update is called once per frame
    void Update()
    {
        // サイン波を使用して 0.0 〜 1.0 の値を作成
        // 公式: alpha = (sin(時間 * 速度) + 1) / 2
        float alpha = (Mathf.Sin(Time.time * speed) + 1.0f) / 2.0f;

        // 色を取得してアルファ値を更新し、再代入
        Color c = tap_to_startImage.color;
        c.a = alpha;
        tap_to_startImage.color = c;
    }
    public void OnClick()
    {
        SEManager.instance?.PlayToNextSE();
        login_ui.SetActive(true);
        targetUI.SetActive(false);
    }
    private void OnDestroy() // 終了時にイベント登録を解除する
    {
        if (inputManager == null) return;
        inputManager.OnMouseLeftButtonClicked -= OnClick;
        inputManager.OnMouseRightButtonClicked -= OnClick;
    }
}
