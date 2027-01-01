namespace IeuanWalker.MinimalApi.Endpoints.Generator.Helpers;

static class RequestBindingTypeHelpers
{
	internal static string ConvertFromRequestBindingType(this RequestBindingTypeEnum requestType) => requestType switch
	{
		RequestBindingTypeEnum.FromBody => "FromBody",
		RequestBindingTypeEnum.FromQuery => "FromQuery",
		RequestBindingTypeEnum.FromRoute => "FromRoute",
		RequestBindingTypeEnum.FromHeader => "FromHeader",
		RequestBindingTypeEnum.FromForm => "FromForm",
		RequestBindingTypeEnum.AsParameters => "AsParameters",
		_ => throw new NotImplementedException()
	};
}

public enum RequestBindingTypeEnum
{
	FromBody,
	FromHeader,
	FromRoute,
	FromQuery,
	FromForm,
	AsParameters
}
