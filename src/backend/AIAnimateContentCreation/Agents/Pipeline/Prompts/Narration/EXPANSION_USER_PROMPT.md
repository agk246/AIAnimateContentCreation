# Purpose
# This user prompt template is for long-form expansion requests.
# It sends current scene state and asks for only minimal, targeted expansion.

Topic: {{TOPIC}}
Target duration: {{TARGET_DURATION_SECS}} seconds
These scenes are too short for a full explainer. Expand underwritten scenes.

SCENES TO REVISE:
{{CURRENT_SCENES_JSON}}

Return JSON object:
{"scenes":[{"scene_number":int,"role":string,"narration":string,"visual_description":string}]}
