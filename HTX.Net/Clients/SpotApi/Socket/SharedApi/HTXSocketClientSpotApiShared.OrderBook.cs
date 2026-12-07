using HTX.Net.Interfaces.Clients.SpotApi;
﻿using CryptoExchange.Net.Objects.Sockets;
using CryptoExchange.Net.SharedApis;
using CryptoExchange.Net;
using HTX.Net.Enums;
using HTX.Net.Objects.Models.Socket;

namespace HTX.Net.Clients.SpotApi
{
    internal partial class HTXSocketClientSpotSharedApi
    {
        #region Get Order Book

        async Task<IExchangeCallResult<SharedOrderBook>> IGetOrderBook.GetOrderBookAsync(GetOrderBookRequest request, CancellationToken ct)
            => await GetOrderBookAsync(request, ct).ConfigureAwait(false);

        public GetOrderBookOptions GetOrderBookOptions { get; } = new GetOrderBookOptions(_exchangeName, new[] { 5, 20, 150, 400 }, false);
        public async Task<QueryResult<SharedOrderBook>> GetOrderBookAsync(GetOrderBookRequest request, CancellationToken ct)
        {
            var validationError = GetOrderBookOptions.ValidateRequest(request, this);
            if (validationError != null)
                return QueryResult.Fail<SharedOrderBook>(Exchange, validationError);

            var result = await _api.GetOrderBookAsync(
                request.Symbol!.GetSymbol(FormatSymbol),
                request.Limit ?? 400,
                ct: ct).ConfigureAwait(false);
            if (!result.Success)
                return QueryResult.Fail<SharedOrderBook>(result);

            return QueryResult.Ok(result, new SharedOrderBook(SharedQuantityType.BaseAsset, result.Data.SequenceNumber, result.Data.Asks, result.Data.Bids));
        }

        #endregion

        #region Subscribe Order Book

        public SubscribeOrderBookOptions SubscribeOrderBookOptions { get; } = new SubscribeOrderBookOptions(_exchangeName, false, new[] { 5, 10, 20, 150 }, false);
        public async Task<WebSocketResult<UpdateSubscription>> SubscribeToOrderBookUpdatesAsync(SubscribeOrderBookRequest request, Action<DataEvent<SharedOrderBook>> handler, CancellationToken ct)
        {
            var validationError = SubscribeOrderBookOptions.ValidateRequest(request, this);
            if (validationError != null)
                return WebSocketResult.Fail<UpdateSubscription>(_exchangeName, validationError);

            var symbol = request.Symbol!.GetSymbol(FormatSymbol);

            if (request.Limit == null || request.Limit == 150)
            {
                var result = await _api.SubscribeToPartialOrderBookUpdates1SecondAsync(symbol, 0, update => handler(
                    update.ToType(
                        new SharedOrderBook(SharedQuantityType.BaseAsset, update.Data.Version, update.Data.Asks, update.Data.Bids))), ct).ConfigureAwait(false);

                return result;
            }
            else
            {
                var result = await _api.SubscribeToPartialOrderBookUpdates100MillisecondAsync(symbol, request.Limit ?? 20, update => handler(
                    update.ToType(
                        new SharedOrderBook(SharedQuantityType.BaseAsset, update.Data.Version, update.Data.Asks, update.Data.Bids))), ct).ConfigureAwait(false);

                return result;
            }
        }

        #endregion

        #region Subscribe To Incremental Order Book Updates

        public SubscribeIncrementalOrderBookOptions SubscribeIncrementalOrderBookOptions { get; } = new SubscribeIncrementalOrderBookOptions(_exchangeName, false, [5, 20, 150, 400], false, SharedOrderBookSubscriptionType.OnlyIncremental)
        {
        };
        public async Task<WebSocketResult<UpdateSubscription>> SubscribeToIncrementalOrderBookUpdatesAsync(SubscribeOrderBookRequest request, Action<DataEvent<SharedIncrementalOrderBook>> handler, CancellationToken ct)
        {
            var validationError = SubscribeIncrementalOrderBookOptions.ValidateRequest(request, this);
            if (validationError != null)
                return WebSocketResult.Fail<UpdateSubscription>(_exchangeName, validationError);

            var symbol = request.SymbolName(FormatSymbol);
            var result = await _api.SubscribeToOrderBookChangeUpdatesAsync(
                symbol,
                request.Limit ?? 400,
                update =>
                {
                    handler(update.ToType(new SharedIncrementalOrderBook(
                        SharedQuantityType.BaseAsset,
                        update.Data.PreviousSequenceNumber > 0 ? update.Data.PreviousSequenceNumber + 1 : null,
                        update.Data.SequenceNumber,
                        update.Data.Asks,
                        update.Data.Bids
                        )));
                }
            , ct).ConfigureAwait(false);

            return result;

        }

        #endregion
    }
}
