using System.Text.Json;

namespace Agent.Services;

public static class PlanJsonSchema
{
    public static readonly JsonElement Schema = JsonSerializer.SerializeToElement(new
    {
        type = "object",
        properties = new
        {
            stages = new
            {
                type = "array",
                description = "List of stages in the plan",
                items = new
                {
                    type = "object",
                    properties = new
                    {
                        name = new
                        {
                            type = "string",
                            description = "Stage name"
                        },
                        steps = new
                        {
                            type = "array",
                            description = "List of steps in the stage",
                            items = new
                            {
                                type = "string",
                                description = "Step description"
                            }
                        },
                    },
                    additionalProperties = false
                }
            }
        },
        required = new[] { "stages" },
        additionalProperties = false
    });
}
