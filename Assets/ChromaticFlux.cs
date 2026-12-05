using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.UI;
using KModkit;

public class ChromaticFlux : MonoBehaviour
{
    public KMBombModule module;
    public KMBombInfo bomb;
    public KMAudio audio;
	public KMColorblindMode colorblind;
	public KMRuleSeedable rs;
	
    public KMSelectable valve;
    public KMSelectable switch1;
    public KMSelectable switch2;
    public KMSelectable dial;
	
	public Canvas graph;
    public Image bar1;
    public Image bar2;
    public Image bar3;

    public WaterController waterController;
    public float fillSpeed = 0.001f;
	
	public float answerTolerance = 0.15f;
	
	private int selectedAnswerIndex;
	private float volumeModifier = 0f;

    private float valveOpenAngle = -4.5f;
    private float valveClosedAngle = -139.5f;
    private float onY = -0.004f;
    private float offY = 0.004f;

    private float[] rotations = { 60f, 20f, -20f, -60f };

    private bool switch1State = false;
    private bool switch2State = false;

    private int dialSelect = 0;
    private bool valveState = false;
	
	private Coroutine valveAnimation;
	private Coroutine dialAnimation;
	private Coroutine switch1Animation;
	private Coroutine switch2Animation;
	
	private float valveRotationSpeed = 3f;
	private float dialRotationSpeed = 10f;
	private float switchAnimationSpeed = 15f;
	
	private VialAnswer[] answerSheet;

	private float capturedFillAmount;
	private Color capturedWaterColor;

	private bool hasCapturedAnswer = false;
	private bool emptyCheckDone = false;
	private bool overfillStrikeDone = false;
	private bool isSolved = false;
	
	private static int moduleCount = 1;
	private bool colorblindModeEnabled;
    private int moduleId;

    private Color[] waterColors =
    {
		new Color(0.000f, 0.000f, 1.000f), //Blue
        new Color(1.000f, 0.000f, 0.000f), //Red
        new Color(0.000f, 1.000f, 0.000f), //Green
        Color.white
    };
	
	private int[] dialOrder = { 0, 1, 2, 3 };
	
	private KMAudio.KMAudioRef valveSound;

    void Awake() {
        moduleId = moduleCount++;
		colorblindModeEnabled = colorblind.ColorblindModeActive;

		graph.gameObject.SetActive(colorblindModeEnabled);
    }

    void Start() {
		// RGB Mixture
		answerSheet = new VialAnswer[] {
			new VialAnswer { fillAmount = 30f, waterColor = new Color(0.500f, 0.000f, 0.500f) },
			new VialAnswer { fillAmount = 50f, waterColor = new Color(0.500f, 0.500f, 0.000f) },
			new VialAnswer { fillAmount = 75f, waterColor = new Color(0.000f, 1.000f, 0.000f) },   
			new VialAnswer { fillAmount = 30f, waterColor = new Color(0.330f, 0.330f, 0.330f) },   
			new VialAnswer { fillAmount = 70f, waterColor = new Color(0.000f, 0.500f, 0.500f) },   
			new VialAnswer { fillAmount = 50f, waterColor = new Color(0.900f, 0.450f, 0.450f) },   
			new VialAnswer { fillAmount = 70f, waterColor = new Color(1.000f, 0.000f, 0.000f) },   
			new VialAnswer { fillAmount = 80f, waterColor = new Color(0.000f, 0.000f, 1.000f) },   
			new VialAnswer { fillAmount = 60f, waterColor = new Color(0.450f, 0.900f, 0.450f) },   
			new VialAnswer { fillAmount = 65f, waterColor = new Color(0.450f, 0.450f, 0.900f) }
		};
		
		// Hue Mixture
		/*answerSheet = new VialAnswer[] {
			new VialAnswer { fillAmount = 30f, waterColor = new Color(1.000f, 0.000f, 1.000f) },
			new VialAnswer { fillAmount = 50f, waterColor = new Color(0.500f, 0.500f, 1.000f) },
			new VialAnswer { fillAmount = 75f, waterColor = new Color(0.000f, 1.000f, 0.000f) },   
			new VialAnswer { fillAmount = 30f, waterColor = new Color(1.000f, 0.750f, 0.500f) },   
			new VialAnswer { fillAmount = 70f, waterColor = new Color(0.000f, 1.000f, 1.000f) },   
			new VialAnswer { fillAmount = 50f, waterColor = new Color(0.500f, 1.000f, 0.500f) },   
			new VialAnswer { fillAmount = 70f, waterColor = new Color(1.000f, 0.500f, 0.500f) },   
			new VialAnswer { fillAmount = 80f, waterColor = new Color(1.000f, 1.000f, 0.000f) },   
			new VialAnswer { fillAmount = 60f, waterColor = new Color(1.000f, 0.000f, 0.000f) },   
			new VialAnswer { fillAmount = 65f, waterColor = new Color(0.000f, 0.000f, 1.000f) }
		};*/
		
		var ruleseed = rs.GetRNG();
		if (ruleseed.Seed > 1) ApplyRuleSeed(ruleseed);
		
		CalculateAnswer();

        switch1.OnInteract += delegate {
            ToggleSwitch1();
            return false;
        };

        switch2.OnInteract += delegate {
            ToggleSwitch2();
            return false;
        };

        dial.OnInteract += delegate {
            ToggleDial();
            return false;
        };

        valve.OnInteract += delegate {
            ToggleValve();
            return false;
        };
    }

	void Update() {
		UpdateBarGraph(waterController.CurrentWaterColor);
		
		if (!valveState || isSolved) {
			StopValveSound();
			return;
		}

		// Emptying the bottle
		if (switch1State && !switch2State) {

			StartValveSound();

			waterController.fillAmount -= fillSpeed * Time.deltaTime;

			waterController.fillAmount = Mathf.Max(waterController.fillAmount, 0.01f);

			if (waterController.fillAmount <= 0.01f && !emptyCheckDone)	{
				StopValveSound();

				emptyCheckDone = true;

				if (hasCapturedAnswer && IsCorrectAnswer(capturedFillAmount, capturedWaterColor)) {
					audio.PlayGameSoundAtTransform(KMSoundOverride.SoundEffect.CorrectChime, transform);
					isSolved = true;

					waterController.HideWater();

					module.HandlePass();
				} else {
					module.HandleStrike();
				}
			}
		}

		// Filling the bottle
		else if (switch2State && !switch1State)	{

			StartValveSound();

			float previousFill = waterController.fillAmount;

			waterController.fillAmount += fillSpeed * Time.deltaTime;

			waterController.fillAmount = Mathf.Min(waterController.fillAmount, 0.99f);

			float addedAmount = waterController.fillAmount - previousFill;

			if (addedAmount > 0f) waterController.MixWater(waterColors[dialSelect], addedAmount);

			if (waterController.fillAmount >= 0.99f && !overfillStrikeDone)	{
				StopValveSound();

				overfillStrikeDone = true;

				module.HandleStrike();
				Debug.LogFormat("[Chromatic Flux #{0}] Overfilled the bottle. STRIKE.", moduleId);
			}
		} else {
			StopValveSound();
		}
	}

	void ToggleSwitch1() {
		Transform switchButton = switch1.transform.GetChild(0);
		float targetY = switch1State ? offY : onY;
		
		if (valveState && !isSolved)	{
			module.HandleStrike();
			Debug.LogFormat("[Chromatic Flux #{0}] Tried to press a switch while the valve was opened. STRIKE.", moduleId);
			return;
		}
		
		audio.PlayGameSoundAtTransform(KMSoundOverride.SoundEffect.Switch, transform);
		switch1.AddInteractionPunch(0.5f);
		
		switch1State = !switch1State;

		if (switch1Animation != null)
			StopCoroutine(switch1Animation);

		switch1Animation = StartCoroutine(AnimateSwitch(switchButton, targetY, 1));
	}

	void ToggleSwitch2() {
		Transform switchButton = switch2.transform.GetChild(0);
		float targetY = switch2State ? offY : onY;
		
		if (valveState && !isSolved)	{
			module.HandleStrike();
			Debug.LogFormat("[Chromatic Flux #{0}] Tried to press a switch while the valve was opened. STRIKE.", moduleId);
			return;
		}
		
		audio.PlayGameSoundAtTransform(KMSoundOverride.SoundEffect.Switch, transform);
		switch2.AddInteractionPunch(0.5f);
		
		switch2State = !switch2State;

		if (switch2Animation != null)
			StopCoroutine(switch2Animation);

		switch2Animation = StartCoroutine(AnimateSwitch(switchButton, targetY, 2));
	}

	void ToggleDial() {
		if (valveState && !isSolved) {
			module.HandleStrike();
			Debug.LogFormat("[Chromatic Flux #{0}] Tried to turn the dial while the valve was opened. STRIKE.", moduleId);
			return;
		}
		
		audio.PlaySoundAtTransform("dial", transform);
		dial.AddInteractionPunch(0.5f);
				
		dialSelect = (dialSelect + 1) % 4;

		if (dialAnimation != null)
			StopCoroutine(dialAnimation);

		float targetAngle = rotations[dialSelect];

		dialAnimation = StartCoroutine(AnimateDial(targetAngle));
	}

	void ToggleValve() {
		Transform valveWheel = valve.transform.GetChild(0);
		float targetAngle = valveState ? valveOpenAngle : valveClosedAngle;
		
		if (switch1State && switch2State && !isSolved) {
			module.HandleStrike();
			Debug.LogFormat("[Chromatic Flux #{0}] Tried to turn the valve while INPUT and OUTPUT were open. STRIKE.", moduleId);
			return;
		}
		
		audio.PlaySoundAtTransform("valve-turn", transform);
		valve.AddInteractionPunch(0.25f);
		
		bool openingValve = !valveState;

		if (openingValve) {
			capturedFillAmount = waterController.fillAmount;
			capturedWaterColor = waterController.CurrentWaterColor;

			hasCapturedAnswer = true;
			emptyCheckDone = false;
			overfillStrikeDone = false;
		}

		valveState = !valveState;

		if (valveAnimation != null)
			StopCoroutine(valveAnimation);

		valveAnimation = StartCoroutine(AnimateValve(valveWheel, targetAngle));
	}
	
	// Easier for Ruleseed.
	void CalculateAnswer() {
		string serialNumber = bomb.GetSerialNumber();

		selectedAnswerIndex = int.Parse(serialNumber[serialNumber.Length - 1].ToString());

		string year = YearOfManufacture();

		if (year != "") {
			selectedAnswerIndex = int.Parse(year[year.Length - 1].ToString());
			Debug.LogFormat("[Chromatic Flux #{0}] Manufacture year found: {1}. Using last digit: {2}", moduleId, year, selectedAnswerIndex);
		}

		double voltage = Voltage();

		if (voltage != -1d)	{
			if (voltage > 8.5d)	{
				selectedAnswerIndex += 2;

				Debug.LogFormat("[Chromatic Flux #{0}] Voltage above 8.5V. Adding 2 to answer index.", moduleId);
			} else if (voltage > 1.5d)	{
				selectedAnswerIndex += 1;

				Debug.LogFormat("[Chromatic Flux #{0}] Voltage above 1.5V. Adding 1 to answer index.", moduleId);
			}
		}

		if (selectedAnswerIndex > 9) selectedAnswerIndex -= 9;

		if (bomb.GetOnIndicators().Any()) {
			volumeModifier += 10f;

			Debug.LogFormat("[Chromatic Flux #{0}] Lit indicator detected. Target volume increased by 10.", moduleId);
		} 
		
		if (!bomb.GetOffIndicators().Any()) {
			volumeModifier -= 10f;

			Debug.LogFormat("[Chromatic Flux #{0}] No unlit indicators. Target volume decreased by 10.", moduleId);
		}

		if (bomb.GetPortCount(Port.Parallel) > 0) {
			SwapDialLiquids(1, 2);

			Debug.LogFormat("[Chromatic Flux #{0}] Parallel Port detected. Refined Ember and Carbonated Phosphorus swapped.", moduleId);
		}

		if (bomb.GetBatteryCount() > 0)	{
			SwapDialLiquids(0, 3);

			Debug.LogFormat("[Chromatic Flux #{0}] Battery detected. Liquidated Oxygen and Rinsed Solvant swapped.", moduleId);
		}
		
		UpdateDialColors();

		VialAnswer answer = answerSheet[selectedAnswerIndex];

		Debug.LogFormat("[Chromatic Flux #{0}] Final Answer Index: {1} | Volume: {2:F1}% | Color: {3:F2}% Red, {4:F2}% Green, {5:F2}% Blue", 
			moduleId, 
			selectedAnswerIndex, 
			answer.fillAmount + volumeModifier, 
			answer.waterColor.r * 100f, 
			answer.waterColor.g * 100f, 
			answer.waterColor.b * 100f
		);
	}
	
	//RGB Mixing
	bool IsCorrectAnswer(float amount, Color color) {
		VialAnswer answer = answerSheet[selectedAnswerIndex];
		amount = amount * 100f;

		float modifiedTargetAmount = answer.fillAmount + volumeModifier;

		bool correctAmount = Mathf.Abs(modifiedTargetAmount - amount) <= answerTolerance * 100f;

		bool correctColor =
			Mathf.Abs(answer.waterColor.r - color.r) <= answerTolerance &&
			Mathf.Abs(answer.waterColor.g - color.g) <= answerTolerance &&
			Mathf.Abs(answer.waterColor.b - color.b) <= answerTolerance;

		bool correct = correctAmount && correctColor;
		Debug.LogFormat("[Chromatic Flux #{0}] Submitted Answer | Amount: {1:F2}% (Expected: {2:F2}%) | Color: {3:F2}% Red, {4:F2}% Green, {5:F2}% Blue (Expected: {6:F2}% Red, {7:F2}% Green, {8:F2}% Blue) | Tolerance Margin: {9:F2}% | {10}", 
			moduleId, 
			amount, 
			modifiedTargetAmount, 
			color.r * 100f, 
			color.g * 100f, 
			color.b * 100f, 
			answer.waterColor.r * 100f, 
			answer.waterColor.g * 100f, 
			answer.waterColor.b * 100f, 
			answerTolerance * 100f, 
			correct ? "SOLVED" : "STRIKE"
		);

		return correct;
	}
	
	//Hue MIXING
	/*bool IsCorrectAnswer(float amount, Color color) {
		VialAnswer answer = answerSheet[selectedAnswerIndex];
		amount = amount * 100f;

		float modifiedTargetAmount = answer.fillAmount + volumeModifier;
		bool correctAmount = Mathf.Abs(modifiedTargetAmount - amount) <= answerTolerance * 100f;

		float hActual, sActual, vActual;
		float hExpected, sExpected, vExpected;

		Color.RGBToHSV(color, out hActual, out sActual, out vActual);
		Color.RGBToHSV(answer.waterColor, out hExpected, out sExpected, out vExpected);

		float hueDiff = Mathf.Abs(Mathf.DeltaAngle(hActual * 360f, hExpected * 360f)) / 360f;
		bool checkHue = sActual > 0.1f && sExpected > 0.1f && vActual > 0.1f && vExpected > 0.1f;

		bool correctHue = !checkHue || hueDiff <= answerTolerance;
		bool correctSat = Mathf.Abs(sActual - sExpected) <= answerTolerance;
		bool correctVal = Mathf.Abs(vActual - vExpected) <= answerTolerance;

		bool correctColor = correctHue && correctSat; //&& correctVal;
		bool correct = correctAmount && correctColor;

		Debug.LogFormat(
			"[Chromatic Flux #{0}] Submitted Answer | Amount: {1:F2}% (Expected: {2:F2}%) | HSV Actual: ({3:F2}, {4:F2}, {5:F2}) | HSV Expected: ({6:F2}, {7:F2}, {8:F2}) | {9}",
			moduleId, amount, modifiedTargetAmount, hActual, sActual, vActual, hExpected, sExpected, vExpected, correct ? "SOLVED" : "STRIKE"
		);

		return correct;
	}*/
	
	//Moded widget checks.
    private double Voltage() {
        if (bomb.QueryWidgets("volt", "").Count() != 0) {
            double TempVoltage = double.Parse(bomb.QueryWidgets("volt", "")[0].Substring(12).Replace("\"}", ""));
            return TempVoltage;
        }
        return -1d;
    }
	
    private string YearOfManufacture() {
		var dateWidget = bomb.QueryWidgets("manufacture", "");
		if (dateWidget != null && dateWidget.Count > 0) {
			var data = JsonConvert.DeserializeObject<Dictionary<string, string>>(dateWidget[0]);

			if (data.ContainsKey("year")) return data["year"];
		}
        return "";
    }

	void StartValveSound() {
		if (valveSound == null)	{
			valveSound = audio.PlaySoundAtTransformWithRef("water-flow", valve.transform);
		}
	}

	void StopValveSound() {
		if (valveSound != null)	{
			valveSound?.StopSound();
			valveSound = null;
		}
	}
	
	private void OnDestroy () {
		valveSound?.StopSound();
	}
	
	void SwapDialLiquids(int liquidA, int liquidB) {
		int positionA = System.Array.IndexOf(dialOrder, liquidA);
		int positionB = System.Array.IndexOf(dialOrder, liquidB);

		if (positionA < 0 || positionB < 0)
			return;

		int temp = dialOrder[positionA];

		dialOrder[positionA] = dialOrder[positionB];
		dialOrder[positionB] = temp;
	}

	void UpdateBarGraph(Color color) {
	    bar1.fillAmount = color.r;
		bar2.fillAmount = color.g;
		bar3.fillAmount = color.b;
	}

	void UpdateDialColors()	{
		Color[] originalWaterColors = {
			new Color(0f, 0f, 1f),
			new Color(1f, 0f, 0f),
			new Color(0f, 1f, 0f),
			Color.white
		};

		for (int i = 0; i < 4; i++)
		{
			waterColors[i] = originalWaterColors[dialOrder[i]];
		}
	}
	
	void ApplyRuleSeed(MonoRandom random) {
		Debug.LogFormat("[Chromatic Flux #{0}] Rule seed active.", moduleId);
		
		int[] volumes =	{30, 35, 40, 45, 50, 55, 60, 65, 70, 75, 80};

		random.ShuffleFisherYates(answerSheet);
		random.ShuffleFisherYates(dialOrder);
		random.ShuffleFisherYates(volumes);

		for (int i = 0; i < answerSheet.Length; i++) {
			answerSheet[i].fillAmount = volumes[i];
		}

		string[] colors = { "Blue", "Red", "Green", "White" };

		Debug.LogFormat("[Chromatic Flux #{0}] Initial dial order: {1}", moduleId, string.Join(", ", dialOrder.Select(i => colors[i]).ToArray()));

		UpdateDialColors();
	}
	
	IEnumerator AnimateDial(float targetAngle) {
		Quaternion startRotation = dial.transform.localRotation;

		Vector3 targetEuler = dial.transform.localEulerAngles;
		targetEuler.y = targetAngle;

		Quaternion targetRotation = Quaternion.Euler(targetEuler);

		float elapsed = 0f;
		float duration = 1f / dialRotationSpeed;

		while (elapsed < duration)	{
			elapsed += Time.deltaTime;

			float t = Mathf.Clamp01(elapsed / duration);
			t = Mathf.SmoothStep(0f, 1f, t);

			dial.transform.localRotation = Quaternion.Slerp(startRotation, targetRotation, t);

			yield return null;
		}

		dial.transform.localRotation = targetRotation;
		dialAnimation = null;
	}
	
	IEnumerator AnimateSwitch(Transform switchButton, float targetY, int switchNumber) {
		Vector3 startPosition = switchButton.localPosition;

		Vector3 targetPosition = startPosition;
		targetPosition.y = targetY;

		float elapsed = 0f;
		float duration = 1f / switchAnimationSpeed;

		while (elapsed < duration) {
			elapsed += Time.deltaTime;

			float t = Mathf.Clamp01(elapsed / duration);
			t = Mathf.SmoothStep(0f, 1f, t);

			switchButton.localPosition = Vector3.Lerp(startPosition, targetPosition, t);

			yield return null;
		}

		switchButton.localPosition = targetPosition;

		if (switchNumber == 1)
			switch1Animation = null;
		else
			switch2Animation = null;
	}
	
	IEnumerator AnimateValve(Transform valveWheel, float targetAngle) {
		Quaternion startRotation = valveWheel.localRotation;

		Vector3 targetEuler = valveWheel.localEulerAngles;
		targetEuler.y = targetAngle;

		Quaternion targetRotation = Quaternion.Euler(targetEuler);

		float elapsed = 0f;
		float duration = 1f / valveRotationSpeed;

		while (elapsed < duration)	{
			elapsed += Time.deltaTime;

			float t = Mathf.Clamp01(elapsed / duration);

			t = Mathf.SmoothStep(0f, 1f, t);

			valveWheel.localRotation = Quaternion.Slerp(startRotation, targetRotation, t);

			yield return null;
		}

		valveWheel.localRotation = targetRotation;
		valveAnimation = null;
	}
}

[System.Serializable]
public class VialAnswer {
    public float fillAmount;
    public Color waterColor;
}