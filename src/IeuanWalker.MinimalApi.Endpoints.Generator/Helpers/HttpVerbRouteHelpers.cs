namespace IeuanWalker.MinimalApi.Endpoints.Generator.Helpers;

static class HttpVerbRouteHelpers
{
	public static string ToMap(this HttpVerb verb)
	{
		return verb switch
		{
			HttpVerb.Get => "MapGet",
			HttpVerb.Post => "MapPost",
			HttpVerb.Put => "MapPut",
			HttpVerb.Patch => "MapPatch",
			HttpVerb.Delete => "MapDelete",
			_ => throw new ArgumentOutOfRangeException(nameof(verb), verb, null)
		};
	}
}

public enum HttpVerb
{
	Get,
	Post,
	Put,
	Patch,
	Delete
}
